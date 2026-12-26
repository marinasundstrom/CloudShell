using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Client.Authentication;
using CloudShell.ControlPlane.Client;
using Spectre.Console;

namespace CloudShell.Cli;

internal sealed record ContextCommand(string Operation, string? Name = null, Uri? Installation = null,
    string? EnvironmentId = null, string? Profile = null) : CliCommand
{
    internal static ContextCommand Parse(IReadOnlyList<string> args)
    {
        var options = OptionReader.Read(args);
        string Id(string value)
        {
            try { return TenantMembership.RequireId(value); }
            catch (ArgumentException) { throw new CliUsageException("Use an identifier for the context and environment."); }
        }
        Uri Address(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var address))
                throw new CliUsageException("Expected an installation URL.");
            try { _ = new CloudShellInstallationClient(address, new EmptyControlPlaneCredential()); }
            catch (ArgumentException ex) { throw new CliUsageException(ex.Message); }
            return address;
        }
        string? ProfileName() => options.ReadOptionalString("--profile") ??
            Environment.GetEnvironmentVariable(CloudShellProfileCredential.ProfileEnvironmentVariable);

        ContextCommand command = options.Positionals switch
        {
            ["context", "add", var name, var url] => new("add", Id(name), Address(url),
                Id(options.ReadOptionalString("--environment") ??
                    throw new CliUsageException("Select --environment <id>. Use environment list <installation-url> to see available IDs.")), ProfileName()),
            ["context", "use" or "remove", var name] => new(options.Positionals[1], Id(name)),
            ["context", "show" or "list" or "clear"] => new(options.Positionals[1]),
            ["environment", "list"] => new("environments"),
            ["environment", "list", var url] => new("environments", Installation: Address(url), Profile: ProfileName()),
            ["environment", "use", var id] => new("switch", EnvironmentId: Id(id)),
            _ => throw new CliUsageException("Use context or environment commands as shown in help.")
        };
        options.ThrowIfUnreadOptions();
        return command;
    }

    internal static async Task<CloudShellInstallationClient> ClientAsync(Uri address, string? profile,
        string? bearerToken, CancellationToken token)
    {
        var value = await CliCredentialResolver.ResolveBearerTokenAsync(bearerToken,
            new CloudShellProfileCredentialOptions { ProfileName = profile }, token);
        if (value is null) throw new CloudShellCredentialUnavailableException("Configure a Control Plane credential before connecting.");
        return new(address, new StaticBearerControlPlaneCredential(value));
    }

    internal async Task<int> ExecuteAsync(IAnsiConsole console, CancellationToken token)
    {
        var store = ContextStore.ForUser();
        var state = store.Read();
        var current = state.Current;
        if (Operation == "list")
        {
            if (state.Entries.Count == 0) console.WriteLine("No saved contexts.");
            foreach (var item in state.Entries) Show(item, item == current);
            return 0;
        }
        if (Operation == "clear")
        {
            store.Update(state, state with { Active = null });
            console.WriteLine("No active context.");
            return 0;
        }
        if (Operation == "remove")
        {
            var item = state.Find(Name!);
            if (item.LoginId is not null)
                throw new CliUsageException("Use cloudshell logout with the context name to delete a stored login.");
            store.Update(state, new(current == item ? null : state.Active, state.Entries.Where(e => e != item).ToArray()));
            console.WriteLine($"Removed {item.Name}.");
            return 0;
        }
        if (Operation == "add" && state.Entries.Any(e => e.Name.Equals(Name, StringComparison.OrdinalIgnoreCase)))
            throw new CliUsageException("Context already exists. Use another name or remove it first.");

        var saved = Operation == "use" ? state.Find(Name!) : Installation is null ? current : null;
        var address = Installation ?? saved?.Context.Installation ??
            throw new CliUsageException("Choose a context or provide an installation URL.");
        var profile = saved?.Profile ?? Profile;
        try
        {
            var bearer = Environment.GetEnvironmentVariable("CLOUDSHELL_CONTROL_PLANE_TOKEN");
            var client = saved is null ? await ClientAsync(address, profile, bearer, token)
                : await CliSession.ConnectAsync(saved, bearer, token);
            if (Operation == "environments")
            {
                var available = await client.ListAsync(token);
                var count = 0;
                foreach (var context in available)
                {
                    if (saved is not null && WithEnvironment(saved.Context, context.Identity.EnvironmentId) != context) continue;
                    console.WriteLine($"{(context == current?.Context ? "*" : " ")} {Describe(context)}");
                    count++;
                }
                if (count == 0) console.WriteLine("No accessible environments verified.");
                return count == 0 ? 1 : 0;
            }

            var environment = EnvironmentId ?? saved!.Context.Identity.EnvironmentId;
            var expected = saved is null ? null : WithEnvironment(saved.Context, environment);
            using var connection = await client.ConnectAsync(environment, expected, token);
            var selection = new SavedContext(saved?.Name ?? Name!, connection.Context!, profile, saved?.LoginId);
            if (Operation != "show")
            {
                var entries = state.Entries.Where(e => e != saved).Append(selection).ToArray();
                store.Update(state, new(selection.Name, entries));
            }
            Show(selection, true);
            if (Operation == "show")
            {
                console.WriteLine($"Actor fingerprint {selection.Context.Identity.Actor}");
                console.WriteLine(selection.LoginId is null ? $"Credential profile {selection.Profile ?? "(default)"}" : "Interactive login");
            }
            return 0;
        }
        catch (CloudShellCredentialUnavailableException)
        {
            console.WriteLine("Configure a credential profile or set CLOUDSHELL_CONTROL_PLANE_TOKEN before connecting.");
            return 1;
        }
        catch (IOException)
        {
            console.WriteLine("Could not save the selected context. Check the configuration directory and retry.");
            return 1;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            console.WriteLine(saved?.LoginId is null
                ? "Context unavailable. Check credentials, destination access and context configuration."
                : "Context unavailable. Check destination access or renew with cloudshell login --context " + saved.Name);
            return 1;
        }

        void Show(SavedContext item, bool active) =>
            console.WriteLine($"{(active ? "*" : " ")} {item.Name}  {Describe(item.Context)}  {item.Context.Installation}");

        static CloudShellContext WithEnvironment(CloudShellContext source, string environment) =>
            source with { Identity = source.Identity with { EnvironmentId = environment } };
    }

    internal static string Describe(CloudShellContext context) =>
        $"Installation {context.Identity.InstallationId}  Tenant {context.Identity.TenantId ?? "(none)"}  Environment {context.Identity.EnvironmentId}";
}
