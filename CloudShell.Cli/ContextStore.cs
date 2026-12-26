using CloudShell.Abstractions.ControlPlane;
using CloudShell.Client.Authentication;
using System.Text.Json;

namespace CloudShell.Cli;

internal sealed record SavedContext(string Name, CloudShellContext Context, string? Profile, Guid? LoginId = null);
internal sealed record ContextState(string? Active, IReadOnlyList<SavedContext> Entries)
{
    internal SavedContext Find(string name) =>
        Entries.SingleOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException("Unknown context. Use cloudshell context list.");

    internal SavedContext? Current => Active is null ? null : Find(Active);
}

internal sealed class ContextStore(string file)
{
    internal static ContextStore ForUser()
    {
        var directory = Environment.GetEnvironmentVariable(CloudShellProfileCredential.ConfigDirectoryEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(directory))
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                CloudShellProfileCredential.DefaultConfigDirectoryName);
        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("Use an absolute CloudShell configuration directory.");
        return new(Path.Combine(directory, "contexts.json"));
    }

    internal ContextState Read()
    {
        try
        {
            var state = JsonSerializer.Deserialize<ContextState>(File.ReadAllText(file));
            if (state?.Entries is null) throw new JsonException();
            _ = state.Current;
            return state;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(null, []);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("Cannot read CloudShell contexts. Check contexts.json.");
        }
    }

    internal void Update(ContextState previous, ContextState next, Action? beforeCommit = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var gate = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var latest = Read();
        if (previous.Active != latest.Active || !previous.Entries.SequenceEqual(latest.Entries))
            throw new InvalidOperationException("Contexts changed. Retry the command.");
        var temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options)) JsonSerializer.Serialize(stream, next);
            beforeCommit?.Invoke();
            File.Move(temp, file, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
