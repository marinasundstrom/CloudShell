using System.Globalization;
using System.Text;

namespace CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;

internal sealed class BrokerRatePreview
{
    private readonly RabbitMQBrokerThroughputSample[] samples;

    internal BrokerRatePreview(IEnumerable<RabbitMQBrokerThroughputSample> throughput)
    {
        samples = throughput.TakeLast(100).ToArray();
        Maximum = Math.Max(1, samples.SelectMany(s => new[] { s.PublishRate, s.DeliverGetRate, s.AckRate })
            .Where(Reported).Max() ?? 0);
        Publish = Path(s => s.PublishRate);
        Delivery = Path(s => s.DeliverGetRate);
        Acknowledgement = Path(s => s.AckRate);
    }

    private static bool Reported(double? value) => value is >= 0 and < double.PositiveInfinity;
    internal double Maximum { get; }
    internal string Publish { get; }
    internal string Delivery { get; }
    internal string Acknowledgement { get; }
    internal bool HasData => Publish.Length + Delivery.Length + Acknowledgement.Length > 0;
    internal string Window => samples.Length switch
    {
        0 => "",
        1 => samples[0].Timestamp.ToLocalTime().ToString("HH:mm:ss"),
        _ => $"{samples[0].Timestamp.ToLocalTime():HH:mm:ss}–{samples[^1].Timestamp.ToLocalTime():HH:mm:ss}"
    };

    private string Path(Func<RabbitMQBrokerThroughputSample, double?> select)
    {
        var path = new StringBuilder();
        var connected = false;
        for (var i = 0; i < samples.Length; i++)
        {
            var rate = select(samples[i]);
            if (!Reported(rate))
            {
                connected = false;
                continue;
            }

            var x = samples.Length == 1 ? 200 : 4 + 392d * i / (samples.Length - 1);
            var y = 96 - 92 * rate.GetValueOrDefault() / Maximum;
            path.Append(CultureInfo.InvariantCulture, $"{(connected ? 'L' : 'M')}{x:0.##} {y:0.##}");
            // Round caps on a zero-length segment show an isolated reading as a dot.
            if (!connected && (i == samples.Length - 1 || !Reported(select(samples[i + 1]))))
                path.Append("h0");
            connected = true;
        }
        return path.ToString();
    }
}
