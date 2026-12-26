using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Client;
using Spectre.Console;
using System.Diagnostics;

namespace CloudShell.Cli;

internal sealed record IdentityCommand(string Operation, string? Name, Uri? Installation = null,
    string? EnvironmentId = null, bool NoBrowser = false) : CliCommand
{
    internal static IdentityCommand Parse(IReadOnlyList<string> args)
    {
        var options = OptionReader.Read(args);
        var name = options.ReadOptionalString("--context");
        var environment = args[0] == "login" ? options.ReadOptionalString("--environment") : null;
        Uri? url = null;
        try
        {
            if (name is not null) TenantMembership.RequireId(name);
            if (environment is not null) TenantMembership.RequireId(environment);
            if (options.Positionals is ["login", var address])
            {
                if (!Uri.TryCreate(address, UriKind.Absolute, out url)) throw new ArgumentException();
                _ = new CloudShellInstallationClient(url, new EmptyControlPlaneCredential());
                url = new Uri(url.AbsoluteUri.TrimEnd('/') + "/");
            }
            else if (options.Positionals.Count != 1) throw new ArgumentException();
        }
        catch (ArgumentException) { throw new CliUsageException("Use login [installation-url], logout or whoami with a valid context name."); }
        var command = new IdentityCommand(args[0], name, url, environment, args[0] == "login" && options.ReadFlag("--no-browser"));
        options.ThrowIfUnreadOptions();
        return command;
    }

    internal async Task<int> ExecuteAsync(IAnsiConsole console, CancellationToken token)
    {
        var store = ContextStore.ForUser();
        var state = store.Read();
        var name = Name ?? (Installation is null ? state.Active : "default");
        var saved = state.Entries.SingleOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (saved is null && Installation is null)
            return Fail("No matching context. Run cloudshell login <installation-url>.");
        if (Operation != "whoami" && saved is { LoginId: null })
            return Fail("This context uses existing credentials. Choose another --context for interactive login.");
        if (saved is not null && Installation is not null && saved.Context.Installation != Installation)
            return Fail("That context belongs to another installation. Choose another --context.");

        try
        {
            if (Operation == "logout")
            {
                store.Update(state, new(saved == state.Current ? null : state.Active,
                    state.Entries.Where(e => e != saved).ToArray()), () => new CliSession(saved!).Delete());
                console.WriteLine($"Signed out of {name} on this device.");
                return 0;
            }
            if (Operation == "whoami")
            {
                var client = await CliSession.ConnectAsync(saved!, Environment.GetEnvironmentVariable("CLOUDSHELL_CONTROL_PLANE_TOKEN"), token);
                using var connection = await client.ConnectAsync(saved!.Context.Identity.EnvironmentId, saved.Context, token);
                var caller = await connection.GetCallerAsync(token);
                if (caller?.Identity != saved.Context.Identity) throw new UnauthorizedAccessException();
                if (!string.IsNullOrWhiteSpace(caller.DisplayName) && !caller.DisplayName.Any(char.IsControl))
                    console.WriteLine($"Account {caller.DisplayName}");
                console.WriteLine($"Actor fingerprint {caller.Identity.Actor}");
                console.WriteLine($"Context {saved.Name}  {ContextCommand.Describe(saved.Context)}");
                console.WriteLine(saved.Context.Installation.AbsoluteUri);
                return 0;
            }

            var address = Installation ?? saved!.Context.Installation;
            var login = await DeviceLogin.AuthenticateAsync(address, Prompt, token);
            var installation = new CloudShellInstallationClient(address, new StaticBearerControlPlaneCredential(login.AccessToken));
            var selected = EnvironmentId ?? saved?.Context.Identity.EnvironmentId;
            if (selected is null)
            {
                var environments = await installation.ListAsync(token);
                if (environments.Count == 0) return Fail("No accessible environments were verified.");
                if (environments.Count == 1) selected = environments[0].Identity.EnvironmentId;
                else
                {
                    foreach (var choice in environments) console.WriteLine(ContextCommand.Describe(choice));
                    if (Console.IsInputRedirected) return Fail("Select an environment using --environment <id>.");
                    console.Write("Environment ID: ");
                    selected = await Console.In.ReadLineAsync(token);
                    if (string.IsNullOrWhiteSpace(selected)) return Fail("No environment selected.");
                }
            }
            using var binding = await installation.ConnectAsync(selected, cancellationToken: token);
            var context = binding.Context!;
            if (saved is not null && saved.Context.Identity with { EnvironmentId = context.Identity.EnvironmentId } != context.Identity)
                return Fail("The account or installation changed. Sign out first or choose another --context.");
            var entry = new SavedContext(name!, context, null, Guid.NewGuid());
            try
            {
                var session = new CliSession(entry);
                try
                {
                    session.Write(login);
                    store.Update(state, new(entry.Name, state.Entries.Where(e => e != saved).Append(entry).ToArray()),
                        saved is null ? null : () => new CliSession(saved).Delete());
                }
                catch
                {
                    session.Delete();
                    throw;
                }
            }
            catch (Exception) { return Fail("Cannot save login. Check the OS credential store and CloudShell configuration directory."); }
            console.WriteLine($"Signed in to {entry.Name}. {ContextCommand.Describe(context)}");
            console.WriteLine($"Expires {login.ExpiresOn:u}. Run cloudshell login to renew.");
            return 0;
        }
        catch (OperationCanceledException) { return Fail("Sign-in or identity request cancelled or timed out."); }
        catch (UnauthorizedAccessException) { return Fail("Approval or environment access denied."); }
        catch (Exception)
        {
            return Fail(Operation switch
            {
                "login" => "Login failed. Check the installation URL, CLI sign-in configuration and environment access.",
                "logout" => "Could not remove the login. Check the OS credential store and configuration directory.",
                _ => "Cannot verify the current account. Check access or run cloudshell login again."
            });
        }

        int Fail(string message) { console.WriteLine(message); return 1; }

        void Prompt(Uri url, string code)
        {
            console.WriteLine($"Open {url.AbsoluteUri}");
            console.WriteLine($"Enter code {code} to sign in. Do not share it.");
            if (NoBrowser) return;
            try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception) { console.WriteLine("Open the URL above in your browser."); }
        }
    }
}
