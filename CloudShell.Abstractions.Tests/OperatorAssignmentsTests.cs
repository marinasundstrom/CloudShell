using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Hosting.Components.Pages.Resources;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class OperatorAssignmentsTests
{
    [Fact]
    public async Task ReviewRequiresIndividualConfirmationAndClearsSelectionOnRefresh()
    {
        var manager = DispatchProxy.Create<IResourceManager, Manager>();
        var state = (Manager)(object)manager;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(manager);
        services.AddSingleton(state);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<Section>();
            Assert.DoesNotContain("Subject fingerprint", view.ToHtmlString());
            var section = state.Section!;
            await section.Refresh();
            Assert.Contains("Some identities could not be verified", view.ToHtmlString());
            Assert.Contains("Resource no longer registered", view.ToHtmlString());
            section.Select();
            Assert.Contains("Confirm revocation", view.ToHtmlString());
            await section.Refresh();
            await section.Confirm();
            Assert.False(state.Removed);
            section.Select();
            await section.Confirm();
            Assert.True(state.Removed);
            Assert.Contains("Assignment revoked", view.ToHtmlString());
            Assert.DoesNotContain("Subject fingerprint", view.ToHtmlString());
        });
    }

    public sealed class Section : OperatorAssignmentsSection
    {
        [Inject] public Manager State { get; set; } = null!;
        protected override void OnInitialized() => State.Section = this;
        public async Task Refresh() { await ReviewAsync(); StateHasChanged(); }
        public void Select() { SelectAssignment(State.Finding); StateHasChanged(); }
        public async Task Confirm() { await ConfirmAsync(); StateHasChanged(); }
    }

    public class Manager : DispatchProxy
    {
        public Section? Section;
        public bool Removed;
        public readonly OperatorAssignmentFinding Finding = new(Guid.NewGuid(),
            OperatorAssignmentIssue.ResourceMissing, "orders-api", "orders", "ABCDEF123456");

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(IResourceManager.ReviewOperatorAssignmentsAsync))
                return Task.FromResult(new OperatorAssignmentReview(Removed ? [] : [Finding], !Removed));
            if (method?.Name == nameof(IResourceManager.RevokeOperatorAssignmentAsync) &&
                Finding.AssignmentId.Equals(args![0]) && Finding.Issue.Equals(args[1]))
            {
                Removed = true;
                return Task.FromResult(new OperatorAccessChange(false, true));
            }
            throw new NotSupportedException(method?.Name);
        }
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException();
    }
}
