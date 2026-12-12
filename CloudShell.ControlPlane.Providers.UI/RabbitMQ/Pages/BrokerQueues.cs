namespace CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;

internal static class BrokerQueues
{
    internal const string WithoutConsumers = "without-consumers";

    internal static bool HasWaitingMessages(RabbitMQQueueDashboardInfo queue) =>
        queue.MessagesReady > 0 && queue.Consumers == 0;

    internal static RabbitMQQueueDashboardInfo[] Select(IEnumerable<RabbitMQQueueDashboardInfo> queues,
        string search, bool withoutConsumers)
    {
        var query = search.Trim();
        return queues.Where(q => (!withoutConsumers || HasWaitingMessages(q)) &&
                q.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(q => q.Messages)
            .ThenBy(q => q.Name, StringComparer.Ordinal)
            .ToArray();
    }
}
