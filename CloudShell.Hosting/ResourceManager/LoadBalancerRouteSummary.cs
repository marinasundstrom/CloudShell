using System.Globalization;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Localization;

namespace CloudShell.Hosting.ResourceManager;

internal static class LoadBalancerRouteSummary
{
    public static string Format(Resource resource, IStringLocalizer localizer)
    {
        var routes = resource.ResourceLoadBalancerRoutes;
        var total = Count(ResourceAttributeNames.LoadBalancerRouteCount) ?? routes.Count;
        if (total == routes.Count)
        {
            return Breakdown(routes.Count(route => route.Kind == LoadBalancerRouteKind.Http),
                routes.Count(route => route.Kind == LoadBalancerRouteKind.Tcp));
        }

        // A provider can report totals without supplying the complete route inventory.
        return Count(ResourceAttributeNames.LoadBalancerHttpRouteCount) is { } http &&
               Count(ResourceAttributeNames.LoadBalancerTcpRouteCount) is { } tcp && (long)http + tcp == total
            ? Breakdown(http, tcp)
            : localizer["{0} total", total].Value;

        int? Count(string key) =>
            int.TryParse(resource.ResourceAttributes.GetValueOrDefault(key), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : null;

        string Breakdown(int http, int tcp) =>
            localizer["{0} total ({1} HTTP, {2} TCP)", total, http, tcp].Value;
    }
}
