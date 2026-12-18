using System.Text.Json.Serialization;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.Alignment;

public sealed class AlignmentSegment
{
    public V2 Start { get; set; }
    public V2 End { get; set; }
    public V2 Center { get; set; }
    public double Sweep { get; set; }
    [JsonIgnore] public bool IsArc => Math.Abs(Sweep) > 1e-10;
    [JsonIgnore] public double Radius => (Start - Center).Length;
    [JsonIgnore] public double Length => IsArc ? Radius * Math.Abs(Sweep) : (End - Start).Length;
    public (V2 Point, V2 Tangent) At(double distance)
    {
        double f = Math.Clamp(distance / Length, 0, 1);
        if (!IsArc) return (Start + (End - Start) * f, (End - Start).Unit);
        double angle = Math.Atan2(Start.Y - Center.Y, Start.X - Center.X) + Sweep * f;
        var radial = new V2(Math.Cos(angle), Math.Sin(angle));
        return (Center + radial * Radius, radial.Left * Math.Sign(Sweep));
    }
    public AlignmentSegment Reversed() => new() { Start = End, End = Start, Center = Center, Sweep = -Sweep };
}
public sealed class HorizontalAlignment
{
    public List<AlignmentSegment> Segments { get; set; } = [];
    [JsonIgnore] public double Length => Segments.Sum(s => s.Length);
    public (V2 Point, V2 Tangent) At(double station)
    {
        if (Segments.Count == 0) throw new ArgumentException("Alignment is empty.");
        if (station < -1e-6 || station > Length + 1e-6) throw new ArgumentOutOfRangeException(nameof(station));
        double remaining = Math.Clamp(station, 0, Length);
        foreach (var s in Segments)
        {
            if (remaining <= s.Length + 1e-8) return s.At(Math.Min(remaining, s.Length));
            remaining -= s.Length;
        }
        return Segments[^1].At(Segments[^1].Length);
    }
    public V2 Offset(double station, double offset)
    {
        var (p, t) = At(station); return p + t.Left * offset;
    }
    public void Reverse() => Segments = Segments.AsEnumerable().Reverse().Select(s => s.Reversed()).ToList();
    public static HorizontalAlignment Order(IEnumerable<AlignmentSegment> source, double tolerance = 0.001)
    {
        var remaining = source.ToList();
        if (remaining.Count == 0) throw new ArgumentException("Select at least one Model Line or arc.");
        var ends = remaining.SelectMany(s => new[] { s.Start, s.End }).ToList();
        var terminals = ends.Where(p => ends.Count(q => (p - q).Length < tolerance) == 1).ToList();
        if (terminals.Count != 2 || ends.Any(p => ends.Count(q => (p - q).Length < tolerance) > 2))
            throw new ArgumentException("Alignment must be one open chain, without branches, closed loops or duplicate segments.");
        var result = new HorizontalAlignment(); var current = terminals[0];
        while (remaining.Count > 0)
        {
            int index = remaining.FindIndex(s => (s.Start - current).Length < tolerance || (s.End - current).Length < tolerance);
            if (index < 0) throw new ArgumentException("Disconnected alignment curves.");
            var next = remaining[index]; remaining.RemoveAt(index);
            if ((next.Start - current).Length >= tolerance) next = next.Reversed();
            result.Segments.Add(next); current = next.End;
        }
        result.Validate(); return result;
    }
    public void Validate()
    {
        if (Segments.Count == 0 || Length > 100_000) throw new ArgumentException("Alignment is empty or exceeds the 100 km MVP limit.");
        foreach (var s in Segments)
        {
            Metric.RequireFinite(s.Start.X, s.Start.Y, s.End.X, s.End.Y, s.Center.X, s.Center.Y, s.Sweep);
            if (s.Length < 0.01) throw new ArgumentException("Alignment segments must be at least 0.01 m long.");
            if (s.IsArc && (s.Radius < 0.1 || Math.Abs(s.Sweep) >= 2 * Math.PI || (s.At(s.Length).Point - s.End).Length > 0.001))
                throw new ArgumentException("Invalid circular arc.");
        }
        for (int i = 1; i < Segments.Count; i++)
        {
            var prev = Segments[i - 1]; var next = Segments[i];
            if ((prev.End - next.Start).Length > 0.00001) throw new ArgumentException("Curve endpoints must coincide within 0.01 mm.");
            if (prev.At(prev.Length).Tangent.Dot(next.At(0).Tangent) < Math.Cos(Math.PI / 180))
                throw new ArgumentException("Sharp alignment corner: insert a tangent circular arc in Revit before generation (maximum join angle 1°).");
        }
        var points = new List<V2>();
        foreach (var s in Segments)
        {
            int n = Math.Max(1, (int)Math.Ceiling(s.Length / (s.IsArc ? Math.Min(2, Math.Sqrt(0.04 * s.Radius)) : 10)));
            for (int i = 0; i < n; i++) points.Add(s.At(s.Length * i / n).Point);
        }
        points.Add(Segments[^1].End);
        for (int i = 0; i < points.Count - 1; i++)
            for (int j = i + 2; j < points.Count - 1; j++)
                if (Intersects(points[i], points[i + 1], points[j], points[j + 1]))
                    throw new ArgumentException("Alignment intersects or overlaps itself.");
    }
    public static bool Intersects(V2 a, V2 b, V2 c, V2 d)
    {
        var r = b - a; var s = d - c; double denom = r.Cross(s);
        if (Math.Abs(denom) < 1e-10)
        {
            if (Math.Abs((c - a).Cross(r)) > 1e-8) return false;
            double t0 = (c - a).Dot(r) / r.Dot(r), t1 = (d - a).Dot(r) / r.Dot(r);
            return Math.Max(Math.Min(t0, t1), 0) <= Math.Min(Math.Max(t0, t1), 1) + 1e-9;
        }
        double t = (c - a).Cross(s) / denom, u = (c - a).Cross(r) / denom;
        return t >= -1e-9 && t <= 1 + 1e-9 && u >= -1e-9 && u <= 1 + 1e-9;
    }
}
