namespace CloudShell.Hosting.ResourceManager;

// A compact, static layout. Every edge stays in the space between the two
// columns, so an unrelated card cannot hide a connection or appear to own it.
internal static class ResourceRelationshipLayout
{
    internal const int NodeWidth = 210;
    internal const int NodeHeight = 76;
    private const int Padding = 24;
    private const int ColumnStride = 282;
    private const int RowStride = 104;

    internal readonly record struct Position(int X, int Y, int Column);
    internal readonly record struct Route(int X1, int Y1, int BendX, int X2, int Y2)
    {
        public string Path => $"M {X1} {Y1} C {BendX} {Y1}, {BendX} {Y2}, {X2} {Y2}";
    }

    internal static IReadOnlyDictionary<string, Position> Arrange(IEnumerable<string> resourceIds, string? selectedId)
    {
        var ids = resourceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var selected = ids.FirstOrDefault(id => string.Equals(id, selectedId, StringComparison.OrdinalIgnoreCase));
        var positions = new Dictionary<string, Position>(StringComparer.OrdinalIgnoreCase);
        if (selected is not null)
        {
            positions[selected] = new(Padding, Padding, 0);
            var row = 0;
            foreach (var id in ids.Where(id => !string.Equals(id, selected, StringComparison.OrdinalIgnoreCase)))
                positions[id] = new(Padding + ColumnStride, Padding + row++ * RowStride, 1);
        }
        else
        {
            for (var index = 0; index < ids.Length; index++)
                positions[ids[index]] = new(Padding + index % 2 * ColumnStride, Padding + index / 2 * RowStride, index % 2);
        }
        return positions;
    }

    // Give each edge a separate port, ordered by the opposite card. Stable edge
    // order keeps parallel relationships in the same order at both ends.
    internal static Route[] ConnectAll(IReadOnlyDictionary<string, Position> positions,
        IReadOnlyList<(string From, string To, string Kind)> edges)
    {
        var routes = edges.Select(edge => Connect(positions[edge.From], positions[edge.To])).ToArray();
        var ends = edges.SelectMany((edge, index) => new[]
        {
            (Id: edge.From, Other: edge.To, Index: index, Start: true),
            (Id: edge.To, Other: edge.From, Index: index, Start: false)
        });
        foreach (var group in ends.GroupBy(end => end.Id, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderBy(end => positions[end.Other].Y).ToArray();
            for (var i = 0; i < ordered.Length; i++)
            {
                var end = ordered[i];
                var y = positions[end.Id].Y + NodeHeight * (i + 1) / (ordered.Length + 1);
                var route = routes[end.Index];
                routes[end.Index] = end.Start ? route with { Y1 = y } : route with { Y2 = y };
            }
        }
        return routes;
    }

    internal static Route Connect(Position from, Position to) => new(
        from.X + (from.Column == 0 ? NodeWidth : 0), from.Y + NodeHeight / 2,
        Padding + NodeWidth + (ColumnStride - NodeWidth) / 2,
        to.X + (to.Column == 0 ? NodeWidth : 0), to.Y + NodeHeight / 2);
}
