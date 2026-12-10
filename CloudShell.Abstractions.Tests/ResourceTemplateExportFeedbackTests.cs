using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Localization;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.ResourceModel;
using CoreShell;
using Microsoft.Extensions.Localization;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceTemplateExportFeedbackTests
{
    [Theory]
    [InlineData(ResourceDefinitionDiagnosticSeverity.Error, CoreShellNotificationSeverity.Error, false)]
    [InlineData(ResourceDefinitionDiagnosticSeverity.Warning, CoreShellNotificationSeverity.Warning, true)]
    [InlineData(ResourceDefinitionDiagnosticSeverity.Information, CoreShellNotificationSeverity.Success, true)]
    public async Task ExportFeedbackReflectsDiagnosticsAndIncompleteExportDoesNotPopulateImporter(
        ResourceDefinitionDiagnosticSeverity diagnosticSeverity, CoreShellNotificationSeverity expectedSeverity, bool populated)
    {
        var state = new Capture { Severity = diagnosticSeverity };
        var page = new ResourceTemplates();
        Set("ResourceManager", Proxy<IResourceManager>(state));
        Set("Templates", Proxy<IResourceTemplateManager>(state));
        Set("Toasts", Proxy<ICoreShellToastService>(state));
        Set("L", new Localizer());
        Set("ResourceTypeProviders", Array.Empty<IResourceTypeProvider>());
        Set("CapabilityAttributeProviders", Array.Empty<IResourceCapabilityAttributeProvider>());
        await Call("LoadGroupsAsync");
        await Call("ExportSelectedScope");
        Assert.NotNull(state.Toast);
        Assert.Equal(expectedSeverity, state.Toast.Severity);
        Assert.Equal(diagnosticSeverity == ResourceDefinitionDiagnosticSeverity.Information
            ? CoreShellNotificationStatus.Succeeded : CoreShellNotificationStatus.NeedsAttention, state.Toast.Status);
        Assert.Equal(populated, !string.IsNullOrEmpty((string?)Get("ImportDocument")));
        Assert.NotNull(Get("ExportDocument"));
        if (!populated) Assert.Contains("incomplete", (string)Get("StatusMessage")!);

        PropertyInfo Property(string name) => typeof(ResourceTemplates).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Set(string name, object value) => Property(name).SetValue(page, value);
        object? Get(string name) => Property(name).GetValue(page);
        Task Call(string name) => (Task)typeof(ResourceTemplates).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
    }

    private static T Proxy<T>(Capture capture) where T : class
    {
        var proxy = DispatchProxy.Create<T, ManagerProxy>();
        ((ManagerProxy)(object)proxy).Capture = capture;
        return proxy;
    }
    public sealed class Capture
    {
        public ResourceDefinitionDiagnosticSeverity Severity;
        public CoreShellToastRequest? Toast;
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "ListResourceGroupsAsync" => Task.FromResult<IReadOnlyList<ResourceGroup>>([new("group", "Group", "", ["resource"])]),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<CloudShell.Abstractions.ResourceManager.Resource>>([]),
            "ExportResourceTemplateAsync" => Task.FromResult(new ResourceTemplateExportResult(new("Group", []), [new(Capture.Severity, "test", "Export diagnostic")])),
            "PublishAsync" => Publish((CoreShellToastRequest)args![0]!),
            _ => throw new NotSupportedException(method?.Name)
        };
        private Task<CoreShellToast> Publish(CoreShellToastRequest request) { Capture.Toast = request; return Task.FromResult<CoreShellToast>(null!); }
    }
    private sealed class Localizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(name, arguments));
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
