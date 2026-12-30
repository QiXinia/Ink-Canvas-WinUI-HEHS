using System.Numerics;
using System.Runtime.CompilerServices;

namespace InkCanvas.Core.Ink;

/// <summary>
/// Applies the layout engine's suggestions to complete strokes. Retains the original
/// samples across successive pen-ups so a previous correction never becomes new input.
/// </summary>
public sealed class SmartScriptSession
{
    private sealed record Origin(InkStroke Stroke, long Version);
    private readonly ConditionalWeakTable<InkStroke, Origin> _origins = new();

    public void Clear() => _origins.Clear();

    public Dictionary<InkStroke, InkStroke> RefineOnline(InkStroke latest, IReadOnlyList<InkStroke> recent,
        Func<IReadOnlyList<InkStroke>, Dictionary<InkStroke, InkStroke>> refine)
    {
        var live = new List<InkStroke>(Math.Min(41, recent.Count + 1));
        var baseline = new List<InkStroke>(live.Capacity);
        for (int i = Math.Max(0, recent.Count - 40); i < recent.Count; i++)
        {
            var s = recent[i];
            if (ReferenceEquals(s, latest) || s.InkLayerIndex != latest.InkLayerIndex ||
                s.Attributes.EffectiveColor != latest.Attributes.EffectiveColor ||
                !SmartScriptEngine.IsHandwritingStroke(s, out _)) continue;
            live.Add(s);
            baseline.Add(_origins.TryGetValue(s, out var origin) && s.GeometryVersion == origin.Version ? origin.Stroke : s);
        }
        var suggested = refine(baseline);
        live.Add(latest);
        baseline.Add(latest);
        var updates = new Dictionary<InkStroke, InkStroke>();
        var contacts = FindContacts(baseline);
        if (contacts is null) return updates;
        for (int i = 0; i < live.Count; i++)
        {
            var original = baseline[i];
            var next = suggested?.GetValueOrDefault(original);
            bool joins = contacts.Grouped[i] && contacts.Root(i) == contacts.Root(live.Count - 1);
            if (next is null && (!joins || ReferenceEquals(live[i], original))) continue;
            var replacement = Constrain(original, live[i], next ?? original, contacts.Locked[i], contacts.Grouped[i] ? Vector2.Zero : null,
                i == live.Count - 1 || joins ? 0.04f : 0.36f, spacingOnly: false);
            if (ReferenceEquals(replacement, live[i])) continue;
            _origins.Add(replacement, new Origin(original, replacement.GeometryVersion));
            updates[live[i]] = replacement;
        }
        return updates;
    }

    /// <summary>Translate a connected glyph as one unit when adjusting spacing or arranging a selection.</summary>
    public static List<InkStroke> PreserveContacts(IReadOnlyList<InkStroke> original, List<InkStroke> refined,
        bool spacingOnly = false, bool explicitLayout = false)
    {
        if (refined is null || refined.Count != original.Count) return null;
        var contacts = FindContacts(original);
        if (contacts is null) return null;
        var offsets = new Dictionary<int, (List<float> X, List<float> Y)>();
        for (int i = 0; i < original.Count; i++)
        {
            if (!contacts.Grouped[i]) continue;
            int root = contacts.Root(i);
            if (!offsets.TryGetValue(root, out var values)) offsets[root] = values = ([], []);
            Vector2 delta = refined[i].Bounds.Center - original[i].Bounds.Center;
            values.X.Add(delta.X);
            values.Y.Add(delta.Y);
        }
        if (offsets.Count == 0) return refined;
        var deltas = offsets.ToDictionary(x => x.Key, x => new Vector2(Median(x.Value.X), Median(x.Value.Y)));
        if (!spacingOnly && !explicitLayout && !LimitDefaultMovement(original, refined, contacts, deltas)) return null;
        var result = new List<InkStroke>(original.Count);
        bool changed = false;
        for (int i = 0; i < original.Count; i++)
        {
            var locked = contacts.Locked[i];
            var next = refined[i];
            if (contacts.Grouped[i])
                next = Constrain(original[i], original[i], next, locked, deltas[contacts.Root(i)], spacingOnly || explicitLayout ? 1e-6f : 0.04f, spacingOnly);
            else if (deltas.TryGetValue(i, out var limited))
            {
                // Preserve smoothing of single-stroke letters, correcting only
                // the part of the layout shift that would cross a neighbor.
                Vector2 correction = limited - (next.Bounds.Center - original[i].Bounds.Center);
                next = next.Clone();
                next.Transform(Matrix3x2.CreateTranslation(correction), scaleWidth: false);
            }
            result.Add(next);
            changed |= !ReferenceEquals(next, original[i]);
        }
        return changed ? result : null;
    }

    private sealed class Clearance
    {
        public Vector2 Lower = new(float.NegativeInfinity);
        public Vector2 Upper = new(float.PositiveInfinity);

        public void Intersect(Clearance other)
        {
            Lower = Vector2.Max(Lower, other.Lower);
            Upper = Vector2.Min(Upper, other.Upper);
        }

        // Retain at least 30% of the gap even if both sides move. A neighbor
        // should not limit movement away from it or along the other axis.
        public static void Separate(Clearance a, Clearance b, Rect left, Rect right)
        {
            float gapX = right.Left - left.Right;
            float gapY = MathF.Max(right.Top - left.Bottom, left.Top - right.Bottom);
            if (gapX <= 0f && gapY <= 0f)
                a.Lower = a.Upper = b.Lower = b.Upper = Vector2.Zero;
            else if (gapX >= gapY)
            {
                a.Upper.X = MathF.Min(a.Upper.X, .35f * gapX);
                b.Lower.X = MathF.Max(b.Lower.X, -.35f * gapX);
            }
            else
            {
                var (above, below) = left.Bottom < right.Top ? (a, b) : (b, a);
                above.Upper.Y = MathF.Min(above.Upper.Y, .35f * gapY);
                below.Lower.Y = MathF.Max(below.Lower.Y, -.35f * gapY);
            }
        }
    }

    private static bool LimitDefaultMovement(IReadOnlyList<InkStroke> strokes, IReadOnlyList<InkStroke> refined,
        Contacts contacts, Dictionary<int, Vector2> movement)
    {
        var boxes = new Dictionary<int, Rect>();
        for (int i = 0; i < strokes.Count; i++)
        {
            if (!SmartScriptEngine.IsHandwritingStroke(strokes[i], out _)) continue;
            var root = contacts.Root(i);
            boxes[root] = boxes.GetValueOrDefault(root).Union(strokes[i].Bounds);
        }
        var limits = boxes.ToDictionary(pair => pair.Key, _ => new Clearance());
        void Separate(int a, int b)
        {
            if (boxes[a].Left > boxes[b].Left) (a, b) = (b, a);
            Clearance.Separate(limits[a], limits[b], boxes[a], boxes[b]);
        }

        // A hook between two bodies must not attach to the first one seen.
        // Defer all unions until the bounded scan has resolved the nearest
        // candidate. Equidistant alternatives stay separate.
        var sides = new Dictionary<int, (int Body, float Distance)>();
        bool ConsiderSide(int side, int body)
        {
            if (contacts.Grouped[side] || !movement.ContainsKey(body)) return false;
            var stroke = strokes[side];
            if (stroke.Attributes.EffectiveColor != strokes[body].Attributes.EffectiveColor || stroke.Count < 3
                || !SmartScriptEngine.IsSideComponent(boxes[side], stroke.Points[0].Position,
                    stroke.Points[^1].Position, false, boxes[body])) return false;
            float distance = Vector2.DistanceSquared(boxes[side].Center, boxes[body].Center);
            if (sides.TryGetValue(side, out var previous))
            {
                if (distance > previous.Distance) return false;
                if (previous.Body >= 0) Separate(side, previous.Body);
                if (distance == previous.Distance)
                {
                    sides[side] = (-1, distance);
                    return false;
                }
            }
            sides[side] = (body, distance);
            return true;
        }

        var ordered = boxes.OrderBy(pair => pair.Value.Left).ToArray();
        int comparisons = 200_000;
        for (int i = 0; i < ordered.Length; i++)
        {
            var (id, box) = ordered[i];
            for (int j = i + 1; j < ordered.Length; j++)
            {
                var (otherId, other) = ordered[j];
                if (other.Left - box.Right > 36f) break;
                if (--comparisons < 0) return false;
                if (strokes[id].InkLayerIndex != strokes[otherId].InkLayerIndex) continue;
                if (ConsiderSide(id, otherId) || ConsiderSide(otherId, id)) continue;
                Separate(id, otherId);
            }
        }
        foreach (var (side, match) in sides)
        {
            if (match.Body < 0) continue;
            contacts.Join(match.Body, side);
            limits[match.Body].Intersect(limits[side]);
            boxes[match.Body] = boxes[match.Body].Union(boxes[side]);
        }
        foreach (var (id, _) in ordered)
        {
            if (contacts.Root(id) != id) continue;
            var bounds = boxes[id];
            float limit = Math.Clamp(.10f * MathF.Max(bounds.Width, bounds.Height), 2f, 12f);
            if (!movement.TryGetValue(id, out var delta))
                delta = refined[id].Bounds.Center - strokes[id].Bounds.Center;
            var safe = Vector2.Clamp(delta, limits[id].Lower, limits[id].Upper);
            if (safe.LengthSquared() > limit * limit) safe *= limit / safe.Length();
            if (safe != delta) movement[id] = safe;
        }
        return true;
    }

    private static float Median(List<float> values)
    {
        values.Sort();
        return (values[(values.Count - 1) / 2] + values[values.Count / 2]) * 0.5f;
    }

    private static InkStroke Constrain(InkStroke original, InkStroke current, InkStroke proposed, bool[] locked,
        Vector2? groupTranslation, float threshold, bool spacingOnly)
    {
        if (original.Count != proposed.Count || current.Count != original.Count) return current;
        var bounds = original.Bounds;
        float limit = groupTranslation.HasValue ? .75f : Math.Clamp(MathF.Max(bounds.Width, bounds.Height) * .085f, 1.1f, 3f);
        var shift = groupTranslation.HasValue ? proposed.Bounds.Center - bounds.Center : Vector2.Zero;
        var translation = groupTranslation.GetValueOrDefault();
        bool changed = false;
        var points = new InkPoint[original.Count];
        for (int i = 0; i < points.Length; i++)
        {
            var p = original.Points[i];
            var suggested = proposed.Points[i];
            var delta = spacingOnly || locked?[i] == true ? Vector2.Zero : suggested.Position - p.Position - shift;
            if (delta.LengthSquared() > limit * limit) delta *= limit / delta.Length();
            var pos = p.Position + translation + delta;
            var width = spacingOnly ? p.Width : suggested.Width;
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || !float.IsFinite(width)) return current;
            changed |= Vector2.DistanceSquared(current.Points[i].Position, pos) > threshold;
            changed |= !spacingOnly && MathF.Abs(current.Points[i].Width - width) > 0.12f;
            points[i] = new InkPoint(pos.X, pos.Y, p.Pressure, width, p.TimeMs, p.HasPressure, p.TiltX, p.TiltY);
        }
        if (!changed) return current;
        var copy = original.Clone();
        copy.RestorePoints(points);
        copy.Complete();
        return copy;
    }

    private sealed class Contacts(int count)
    {
        // A detached stroke shares layout motion without owning contact points.
        public readonly bool[] Grouped = new bool[count];
        public readonly bool[][] Locked = new bool[count][];
        private readonly int[] _parents = Enumerable.Range(0, count).ToArray();

        public int Root(int i)
        {
            while (i != _parents[i])
            {
                _parents[i] = _parents[_parents[i]];
                i = _parents[i];
            }
            return i;
        }

        public void Join(int left, int right)
        {
            Grouped[left] = Grouped[right] = true;
            _parents[Root(right)] = Root(left);
        }
    }

    private static Contacts FindContacts(IReadOnlyList<InkStroke> strokes)
    {
        // Bound adversarial selections of thousands of fully overlapping strokes.
        // Preserve the original drawing if no safe edit fits the work budget.
        var ordered = Enumerable.Range(0, strokes.Count)
            .Where(i => SmartScriptEngine.IsHandwritingStroke(strokes[i], out _))
            .OrderBy(i => strokes[i].Bounds.Left).ToArray();
        var graph = new Contacts(strokes.Count);
        int comparisons = 200_000, checks = 3_000_000;
        for (int l = 0; l < ordered.Length; l++)
        {
            int i = ordered[l];
            var a = strokes[i];
            var ab = a.Bounds;
            for (int r = l + 1; r < ordered.Length; r++)
            {
                int j = ordered[r];
                var b = strokes[j];
                var bb = b.Bounds;
                if (bb.Left > ab.Right + 24f) break;
                if (--comparisons < 0) return null;
                if (a.InkLayerIndex != b.InkLayerIndex || bb.Top > ab.Bottom + 24f || ab.Top > bb.Bottom + 24f) continue;
                var shorter = MathF.Min(MathF.Max(ab.Width, ab.Height), MathF.Max(bb.Width, bb.Height));
                float radius = Math.Clamp(MathF.Max((a.Attributes.BaseWidth + b.Attributes.BaseWidth) * .70f,
                    MathF.Min(13f, shorter * .11f)), 2.5f, 24f);
                if (bb.Left > ab.Right + radius || bb.Top > ab.Bottom + radius || ab.Top > bb.Bottom + radius) continue;
                int stepA = Math.Max(1, (a.Count + 54) / 56);
                int stepB = Math.Max(1, (b.Count + 54) / 56);
                for (int x = 0; x < Math.Max(1, a.Count - 1); x += stepA)
                {
                    int x1 = Math.Min(a.Count - 1, x + stepA);
                    for (int y = 0; y < Math.Max(1, b.Count - 1); y += stepB)
                    {
                        if (--checks < 0) return null;
                        int y1 = Math.Min(b.Count - 1, y + stepB);
                        if (!Touches(a.Points[x].Position, a.Points[x1].Position,
                            b.Points[y].Position, b.Points[y1].Position, radius)) continue;
                        graph.Join(i, j);
                        Array.Fill(graph.Locked[i] ??= new bool[a.Count], true, x, x1 - x + 1);
                        Array.Fill(graph.Locked[j] ??= new bool[b.Count], true, y, y1 - y + 1);
                    }
                }
            }
        }
        return graph;
    }

    private static bool Touches(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float radius)
    {
        if (MathF.Max(a.X, b.X) + radius < MathF.Min(c.X, d.X) || MathF.Max(c.X, d.X) + radius < MathF.Min(a.X, b.X) ||
            MathF.Max(a.Y, b.Y) + radius < MathF.Min(c.Y, d.Y) || MathF.Max(c.Y, d.Y) + radius < MathF.Min(a.Y, b.Y)) return false;
        if (Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0) return true;
        float sq = radius * radius;
        return DistanceSquared(a, c, d) <= sq || DistanceSquared(b, c, d) <= sq ||
            DistanceSquared(c, a, b) <= sq || DistanceSquared(d, a, b) <= sq;

        static float Side(Vector2 u, Vector2 v, Vector2 w) => (v.X - u.X) * (w.Y - u.Y) - (v.Y - u.Y) * (w.X - u.X);
        static float DistanceSquared(Vector2 p, Vector2 start, Vector2 end)
        {
            var delta = end - start;
            float t = Math.Clamp(Vector2.Dot(p - start, delta) / MathF.Max(1e-8f, delta.LengthSquared()), 0, 1);
            return Vector2.DistanceSquared(p, start + delta * t);
        }
    }
}
