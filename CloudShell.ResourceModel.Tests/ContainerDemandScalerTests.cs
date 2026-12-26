using CloudShell.ControlPlane.Providers;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudShell.ResourceModel.Tests;

public sealed class ContainerDemandScalerTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(5, 1, 3)]
    [InlineData(0, 9, 3)]
    [InlineData(0, long.MaxValue, 4)]
    public void LargerRuleWinsWithinReplicaBounds(int requests, long pending, int expected)
    {
        var rules = new ContainerScalingRules(MaxReplicas: 4, RequestsPerReplica: 2, MessagesPerReplica: 4);
        Assert.Equal(expected, rules.Desired(requests, pending));
        Assert.Equal(2, (rules with { MinReplicas = 2 }).Desired(0, 0));
    }

    [Fact]
    public async Task BacklogWakesWorkersAndMissingOrInProgressWorkPreventsSleep()
    {
        long demand = 8;
        var rules = new ContainerScalingRules(MaxReplicas: 3, IdleSeconds: 1, MessagesPerReplica: 4, SourceResourceId: "jobs", SourceSelector: "pending");
        Task<(long, long)?> Read(ContainerScalingRules policy, CancellationToken _) => Task.FromResult<(long, long)?>(Interlocked.Read(ref demand) switch
        {
            -2 => null,
            -1 => (0, 1),
            var count => (count, 0)
        });
        await using var scaler = new ContainerDemandScaler(rules, null, _ => throw new InvalidOperationException(),
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, Read, NullLogger.Instance);
        await scaler.StartAsync(default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (scaler.WorkerCount != 2) await Task.Delay(50, timeout.Token);
        scaler.UpdateRules(rules with { MessagesPerReplica = 2 });
        while (scaler.WorkerCount != 3) await Task.Delay(50, timeout.Token);
        foreach (var sample in new[] { -2L, -1L })
        {
            Interlocked.Exchange(ref demand, sample);
            await Task.Delay(2500, timeout.Token);
            Assert.Equal(3, scaler.WorkerCount);
        }
        Interlocked.Exchange(ref demand, 0);
        while (scaler.WorkerCount != 0) await Task.Delay(50, timeout.Token);
    }
}
