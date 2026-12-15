using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceConfigurationGuardTests
{
    [Fact]
    public async Task ApplyOnlyClearsTheSubmittedRevisionAfterSuccess()
    {
        var context = new ResourceConfigurationContext("orders");
        context.SetApplyHandler(_ => Task.FromResult(ResourceConfigurationContext.Rejected("Invalid input")));
        context.MarkChanged();
        await context.ApplyAsync();
        Assert.True(context.HasChanges);

        context.SetApplyHandler(_ => throw new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.ApplyAsync());
        Assert.True(context.HasChanges);

        var pending = new TaskCompletionSource<ResourceProcedureResult>();
        context.SetApplyHandler(_ => pending.Task);
        var apply = context.ApplyAsync();
        context.MarkChanged();
        pending.SetResult(ResourceProcedureResult.Completed("Saved"));
        await apply;
        Assert.True(context.HasChanges);
        await context.ApplyAsync();
        Assert.False(context.HasChanges);
    }
}
