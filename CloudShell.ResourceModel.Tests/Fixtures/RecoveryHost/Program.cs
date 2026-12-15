using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using Microsoft.Extensions.Options;

// A real, separately killable controller; the parent test kills only this host.
await using var runtime = new ExecutableApplicationProcessRuntimeController(options: Options.Create(
    new ExecutableProcessRuntimeOptions { OwnershipDirectory = args[0], ShutdownGracePeriod = TimeSpan.FromMilliseconds(50) }));
var type = new ExecutableApplicationResourceTypeProvider();
var resource = new ResourceResolver([ExecutableApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
    .Resolve(new ResourceState("recovery-worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
    {
        [ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath] = "/bin/sleep",
        [ExecutableApplicationResourceTypeProvider.Attributes.Command] = ResourceAttributeValue.FromObject(
            new ExecutableApplicationConfiguration("/bin/sleep", "120", null))
    }));
var diagnostics = await runtime.StartAsync(resource);
await File.WriteAllTextAsync(args[1], diagnostics.Count == 0
    ? runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId!.Value.ToString() : "blocked");
if (diagnostics.Count > 0) return;
await Console.In.ReadLineAsync();
if (args.Length > 2 && args[2] == "restart")
{
    await runtime.RestartAsync(resource);
    await File.WriteAllTextAsync(args[1], runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId!.Value.ToString());
    await Console.In.ReadLineAsync();
}
