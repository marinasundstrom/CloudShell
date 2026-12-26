using CloudShell.Abstractions.ControlPlane;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class LifecycleEventsSectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryRequiresCurrentConfirmationAndWritableSettings(bool readOnly)
    {
        var state = new Manager();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton<ILifecycleEventManager>(state);
        services.AddSingleton(state);
        services.Configure<ResourceManagerUiOptions>(options => options.ReadOnly = readOnly);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<Section>();
            var section = state.View!;
            await section.Refresh();
            Assert.Contains("Preparation incomplete", view.ToHtmlString());
            Assert.Contains("Exit code 42", view.ToHtmlString());
            Assert.Contains("Timed out", view.ToHtmlString());
            Assert.Contains(state.Failure.AttemptId.ToString("N"), view.ToHtmlString());
            Assert.Contains("Environment test", view.ToHtmlString());
            section.Pick();
            Assert.Equal(!readOnly, view.ToHtmlString().Contains("Confirm retry"));
            await section.Refresh();
            await section.Confirm();
            Assert.False(state.Completed);
            section.Pick();
            await section.Confirm();
            Assert.Equal(!readOnly, state.Completed);
            Assert.Contains("Exit code 42", view.ToHtmlString());
            Assert.Equal(!readOnly, view.ToHtmlString().Contains("Manual retry"));
            Assert.Equal(!readOnly, view.ToHtmlString().Contains(state.Audit.Actor));
            Assert.Equal(!readOnly, view.ToHtmlString().Contains(state.Audit.AuditEventId.ToString("D")));
            Assert.DoesNotContain("Retry preparation", view.ToHtmlString());
            state.Denied = true;
            await section.Refresh();
            Assert.DoesNotContain("Environment test", view.ToHtmlString());
            Assert.DoesNotContain(state.Audit.Actor, view.ToHtmlString());
            Assert.DoesNotContain("Exit code 42", view.ToHtmlString());
        });
    }

    public sealed class Section : LifecycleEventsSection
    {
        [Inject] public Manager State { get; set; } = null!;
        protected override void OnInitialized() => State.View = this;
        public async Task Refresh() { await ReviewAsync(); StateHasChanged(); }
        public void Pick() { Select(State.Event); StateHasChanged(); }
        public async Task Confirm() { await ConfirmAsync(); StateHasChanged(); }
    }

    public sealed class Manager : ILifecycleEventManager
    {
        public Section? View;
        public bool Completed, Denied;
        public readonly PreparationRetryAudit Audit = new(new string('B', 64), Guid.NewGuid());
        public readonly PreparationAttempt Failure = new(Guid.NewGuid(), 1, PreparationTrigger.Registration,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, PreparationOutcome.NonZeroExit, 42);
        public readonly LifecycleEvent Event;
        public Manager() => Event = new(Guid.NewGuid(), "EnvironmentCreated", DateTimeOffset.UtcNow, null, true)
        {
            Attempts = [Failure]
        };
        public Task<LifecycleEventReview?> ReviewLifecycleEventsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<LifecycleEventReview?>(Denied ? null : new("alpha", "test",
                [Completed ? Event with
                {
                    CompletedUtc = DateTimeOffset.UtcNow, CanRetry = false,
                    Attempts = [new(Guid.NewGuid(), 2, PreparationTrigger.Retry, DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow, PreparationOutcome.Succeeded, 0) { RetryAudit = Audit }, Failure]
                } : Event])
            {
                TenantStartupAttempts = [new(Guid.NewGuid(), 1, PreparationTrigger.Startup,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, PreparationOutcome.TimedOut, null)]
            });

        public Task<bool?> RetryLifecycleEventAsync(Guid eventId, CancellationToken cancellationToken)
        {
            Assert.Equal(Event.EventId, eventId);
            Completed = true;
            return Task.FromResult<bool?>(true);
        }
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException();
    }
}
