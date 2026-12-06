using InkCanvas.Core.Localization;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue PointGraph(string command, GeometryValue value)
    {
        var items = RequireList(value);
        if (items.Count == 0 || items.Any(item => item.Kind != GeometryKind.Point))
            throw new FormatException("点列表至少需要一个有效点。");
        if (items.Count > 4096) throw new FormatException("点集最多支持 4096 个点。");
        var points = items.Select(item => item.Origin).Distinct().ToArray();
        if (points.Any(point => Math.Abs(point.Z - points[0].Z) > 1e-9))
            throw new FormatException("请选择同一水平面上的点。");
        if (points.Length == 1)
            return new() { Kind = GeometryKind.Curve, Display = points[0].ToString(), Points = points, Paths = [points] };
        var (name, paths) = command switch
        {
            "convexhull" => (Loc.T("modules.geometry.coreLabels.convexHull"), (IReadOnlyList<GeoVector[]>)[ConvexHull(points)]),
            "minimumspanningtree" => (Loc.T("modules.geometry.coreLabels.minimumSpanningTree"), MinimumSpanningTree(points)),
            "delaunaytriangulation" => (Loc.T("modules.geometry.coreLabels.delaunayTriangulation"), PointDiagram(points, voronoi: false)),
            "voronoi" => (Loc.T("modules.geometry.coreLabels.voronoi"), PointDiagram(points, voronoi: true)),
            _ => (Loc.T("modules.geometry.coreLabels.shortestClosedPath"), (IReadOnlyList<GeoVector[]>)[TravelingSalesman(points)]),
        };
        return new() { Kind = GeometryKind.Curve, Display = name, Paths = paths };
    }

    private static GeoVector[] ConvexHull(GeoVector[] points, bool includeCollinear = false)
    {
        var sorted = points.OrderBy(point => point.X).ThenBy(point => point.Y).ToArray();
        var lower = BuildChain(sorted);
        var upper = BuildChain(sorted.Reverse());
        return lower.Take(lower.Count - 1).Concat(upper).ToArray();

        List<GeoVector> BuildChain(IEnumerable<GeoVector> source)
        {
            var chain = new List<GeoVector>();
            foreach (var point in source)
            {
                while (chain.Count >= 2)
                {
                    double turn = (chain[^1] - chain[^2]).Cross(point - chain[^1]).Z;
                    if (turn > 0 || includeCollinear && turn == 0) break;
                    chain.RemoveAt(chain.Count - 1);
                }
                chain.Add(point);
            }
            return chain;
        }
    }

    private List<GeoVector[]> MinimumSpanningTree(GeoVector[] points)
    {
        // Prim's algorithm compares squared distances and keeps only each vertex's closest tree edge.
        var included = new bool[points.Length];
        var closest = new double[points.Length];
        Array.Fill(closest, double.PositiveInfinity);
        closest[0] = 0;
        var parents = new int[points.Length];
        var edges = new List<GeoVector[]>(points.Length - 1);
        for (int count = 0; count < points.Length; count++)
        {
            token.ThrowIfCancellationRequested();
            int next = -1;
            for (int index = 0; index < points.Length; index++)
                if (!included[index] && (next < 0 || closest[index] < closest[next])) next = index;
            included[next] = true;
            if (count > 0) edges.Add([points[parents[next]], points[next]]);
            for (int index = 0; index < points.Length; index++)
            {
                if (included[index]) continue;
                var delta = points[index] - points[next];
                double distance = delta.Dot(delta);
                if (distance >= closest[index]) continue;
                closest[index] = distance;
                parents[index] = next;
            }
        }
        return edges;
    }

    private GeometryValue ShortestDistance(GeometryValue segments, GeoVector start, GeoVector finish, GeometryValue weighted)
    {
        var items = RequireList(segments);
        if (items.Count is < 1 or > 8192 || weighted.Kind != GeometryKind.Boolean
            || items.Any(item => item.Kind != GeometryKind.Segment))
            throw new FormatException("最短路径需要 1 至 8192 条线段、起终点及是否按长度加权。");

        var edges = new Dictionary<GeoVector, List<(GeoVector Target, double Cost)>>();
        foreach (var item in items)
        {
            var first = item.Origin;
            var last = item.Paths[0][^1];
            double cost = weighted.Number == 0 ? 1 : item.Direction.Length;
            AddEdge(first, last, cost);
            AddEdge(last, first, cost);
        }
        if (!edges.ContainsKey(start) || !edges.ContainsKey(finish))
            throw new FormatException("起点和终点必须为线段的端点。");

        var queue = new PriorityQueue<GeoVector, (double Cost, int Order)>();
        var distance = new Dictionary<GeoVector, double> { [start] = 0 };
        var previous = new Dictionary<GeoVector, GeoVector>();
        int order = 0;
        queue.Enqueue(start, (0, order++));
        while (queue.TryDequeue(out var vertex, out var priority))
        {
            token.ThrowIfCancellationRequested();
            if (vertex == finish)
            {
                var path = new List<GeoVector> { finish };
                while (previous.TryGetValue(path[^1], out var point)) path.Add(point);
                path.Reverse();
                return new() { Kind = GeometryKind.Curve, Display = Loc.T("modules.geometry.coreLabels.shortestPath"), Paths = [path.ToArray()],
                    Points = path.Count == 1 ? path : [], Number = priority.Cost };
            }
            if (priority.Cost > distance[vertex]) continue;
            foreach (var edge in edges[vertex])
            {
                double next = priority.Cost + edge.Cost;
                if (next >= distance.GetValueOrDefault(edge.Target, double.PositiveInfinity)) continue;
                distance[edge.Target] = next;
                previous[edge.Target] = vertex;
                queue.Enqueue(edge.Target, (next, order++));
            }
        }
        throw new FormatException("起点与终点之间没有连通路径。");

        void AddEdge(GeoVector from, GeoVector to, double cost)
        {
            if (!edges.TryGetValue(from, out var adjacent)) edges.Add(from, adjacent = []);
            adjacent.Add((to, cost));
        }
    }

    private GeoVector[] TravelingSalesman(GeoVector[] points)
    {
        int size = points.Length;
        if (size > 16) throw new FormatException("精确最短闭合路径最多支持 16 个点。");
        int masks = 1 << (size - 1);
        var costs = new double[masks, size];
        var previous = new int[masks, size];
        var distances = new double[size, size];
        for (int from = 0; from < size; from++)
        for (int to = 0; to < size; to++)
            distances[from, to] = (points[from] - points[to]).Length;
        for (int end = 1; end < size; end++) costs[1 << (end - 1), end] = distances[0, end];
        for (int mask = 1; mask < masks; mask++)
        {
            if ((mask & 127) == 0) token.ThrowIfCancellationRequested();
            for (int end = 1; end < size; end++)
            {
                int endBit = 1 << (end - 1);
                if ((mask & endBit) == 0 || mask == endBit) continue;
                int rest = mask ^ endBit;
                double best = double.PositiveInfinity;
                for (int from = 1; from < size; from++)
                {
                    if ((rest & (1 << (from - 1))) == 0) continue;
                    double length = costs[rest, from] + distances[from, end];
                    if (length >= best) continue;
                    best = length;
                    previous[mask, end] = from;
                }
                costs[mask, end] = best;
            }
        }
        int remaining = masks - 1;
        int last = Enumerable.Range(1, size - 1).MinBy(end => costs[remaining, end] + distances[end, 0]);
        var path = new GeoVector[size + 1];
        path[0] = path[^1] = points[0];
        for (int index = size - 1; index > 0; index--)
        {
            path[index] = points[last];
            int prior = previous[remaining, last];
            remaining ^= 1 << (last - 1);
            last = prior;
        }
        return path;
    }
}
