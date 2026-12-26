using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudShell.Cli;

internal sealed class LoginToken(string accessToken, DateTimeOffset expiresOn)
{
    public string AccessToken { get; } = accessToken;
    public DateTimeOffset ExpiresOn { get; } = expiresOn;
}

// One OS-protected entry per login. The context file holds only a random reference.
// Include the installation in the key so editing its address cannot redirect an existing credential.
internal sealed class CliSession
{
    private readonly Storage storage;

    internal CliSession(SavedContext saved)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("No supported credential store.");
        if (saved.LoginId is not { } id || id == Guid.Empty) throw new InvalidOperationException();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{id:N}|{saved.Context.Installation.AbsoluteUri}|{saved.Context.Identity.Actor}")));
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudShell", "Credentials");
        if (!Path.IsPathFullyQualified(directory)) throw new InvalidOperationException();
        var properties = new StorageCreationPropertiesBuilder(key + ".bin", directory)
            .WithMacKeyChain("CloudShell.Cli", key)
            .WithLinuxKeyring("org.cloudshell.cli", "default", "CloudShell CLI",
                new("application", "cloudshell"), new("session", key)).Build();
        storage = Storage.Create(properties);
    }

    internal void Write(LoginToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(token);
        try
        {
            storage.WriteData(bytes);
            if (!bytes.AsSpan().SequenceEqual(storage.ReadData())) throw new InvalidOperationException();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal LoginToken Read()
    {
        var bytes = storage.ReadData();
        try
        {
            var token = JsonSerializer.Deserialize<LoginToken>(bytes);
            if (token is null || token.ExpiresOn <= DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(token.AccessToken))
                throw new InvalidOperationException();
            return token;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal void Delete()
    {
        storage.Clear(ignoreExceptions: false);
        if (storage.ReadData() is { Length: > 0 }) throw new InvalidOperationException();
    }

    internal static async Task<CloudShellInstallationClient> ConnectAsync(SavedContext saved, string? bearer,
        CancellationToken token)
    {
        if (saved.LoginId is null)
            return await ContextCommand.ClientAsync(saved.Context.Installation, saved.Profile, bearer, token);
        var session = new CliSession(saved).Read();
        return new(saved.Context.Installation, new StaticBearerControlPlaneCredential(session.AccessToken));
    }
}
