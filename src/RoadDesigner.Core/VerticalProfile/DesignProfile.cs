using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.VerticalProfile;

public sealed class ProfilePoint
{
    public double Station { get; set; }
    public double Elevation { get; set; }
    public double CurveLength { get; set; }
}
public sealed class GroundPoint
{
    public double Station { get; set; }
    public double Elevation { get; set; }
    public bool IsAvailable { get; set; } = true;
}
public sealed class DesignProfile
{
    public List<ProfilePoint> Points { get; set; } = [];
    public void Validate(double length)
    {
        if (Points.Count < 2) throw new ArgumentException("Profile requires at least two points.");
        if (Math.Abs(Points[0].Station) > 1e-6 || Math.Abs(Points[^1].Station - length) > 1e-6)
            throw new ArgumentException("Profile must start at relative station 0 and end at the alignment length.");
        for (int i = 0; i < Points.Count; i++)
        {
            var p = Points[i]; Metric.RequireFinite(p.Station, p.Elevation, p.CurveLength);
            if (p.CurveLength < 0 || ((i == 0 || i == Points.Count - 1) && p.CurveLength != 0))
                throw new ArgumentException("Vertical curves are allowed only at interior points, with nonnegative length.");
            if (i > 0 && p.Station - Points[i - 1].Station < 0.01) throw new ArgumentException("Profile points must increase by at least 0.01 m.");
            if (i > 0 && p.CurveLength / 2 + Points[i - 1].CurveLength / 2 > p.Station - Points[i - 1].Station)
                throw new ArgumentException("Vertical curves overlap or extend beyond the profile.");
        }
    }
    public double Grade(int index) => (Points[index + 1].Elevation - Points[index].Elevation) / (Points[index + 1].Station - Points[index].Station);
    public double ElevationAt(double station)
    {
        for (int i = 1; i < Points.Count - 1; i++)
        {
            var p = Points[i]; double begin = p.Station - p.CurveLength / 2;
            if (p.CurveLength > 0 && station >= begin && station <= begin + p.CurveLength)
            {
                double x = station - begin, g1 = Grade(i - 1), g2 = Grade(i);
                return p.Elevation - g1 * p.CurveLength / 2 + g1 * x + (g2 - g1) * x * x / (2 * p.CurveLength);
            }
        }
        int k = Math.Clamp(Points.FindLastIndex(p => p.Station <= station), 0, Points.Count - 2);
        return Points[k].Elevation + Grade(k) * (station - Points[k].Station);
    }
    public IEnumerable<double> CriticalStations() => Points.SelectMany(p => p.CurveLength > 0
        ? new[] { p.Station - p.CurveLength / 2, p.Station, p.Station + p.CurveLength / 2 } : new[] { p.Station });
}
