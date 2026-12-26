using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Authentication;

internal sealed class RoleMappingAudit(IOptionsMonitor<CloudShellAuthenticationOptions> options, AccessAudit audit)
    : IHostedService, IDisposable
{
    private readonly object gate = new();
    private IDisposable? subscription;
    private HashSet<Mapping> previous = [];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            previous = Snapshot(options.CurrentValue);
            subscription = options.OnChange((_, name) =>
            {
                if (name == Options.DefaultName) Refresh();
            });
            Refresh();
        }
        return Task.CompletedTask;
    }

    private void Refresh()
    {
        lock (gate)
        {
            var next = Snapshot(options.CurrentValue);
            foreach (var removed in previous.Except(next))
                audit.RecordMapping(removed.Role, removed.Value, removed.Group, added: false);
            foreach (var added in next.Except(previous))
                audit.RecordMapping(added.Role, added.Value, added.Group, added: true);
            previous = next;
        }
    }

    private readonly record struct Mapping(string Role, string Value, bool Group);

    private static HashSet<Mapping> Snapshot(CloudShellAuthenticationOptions options)
    {
        HashSet<Mapping> mappings = [];
        void Add(Dictionary<string, string[]> roles, bool group)
        {
            foreach (var (role, values) in roles)
                foreach (var value in values)
                    if (!string.IsNullOrWhiteSpace(value))
                        mappings.Add(new(role.ToUpperInvariant(), value.ToUpperInvariant(), group));
        }
        Add(options.RolePermissions, false);
        Add(options.RoleResourceGroups, true);
        return mappings;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => subscription?.Dispose();
}
