namespace RoadDesigner.Core.Geometry;
public readonly record struct TerrainTriangle(V3 A, V3 B, V3 C);
public sealed class TerrainSurface(IEnumerable<TerrainTriangle> source)
{
    private readonly TerrainTriangle[] triangles = source.ToArray();
    public double Elevation(V2 p)
        =>TryElevation(p,out double elevation)?elevation:throw new ArgumentException($"Alignment leaves the terrain at local XY {p.X:F2}, {p.Y:F2} m.");
    public bool TryElevation(V2 p,out double elevation)
    {
        double? result = null;
        foreach (var t in triangles)
        {
            if (p.X < Math.Min(t.A.X,Math.Min(t.B.X,t.C.X))-1e-8 || p.X > Math.Max(t.A.X,Math.Max(t.B.X,t.C.X))+1e-8 || p.Y < Math.Min(t.A.Y,Math.Min(t.B.Y,t.C.Y))-1e-8 || p.Y > Math.Max(t.A.Y,Math.Max(t.B.Y,t.C.Y))+1e-8) continue;
            var ab = t.B.XY-t.A.XY; var ac = t.C.XY-t.A.XY; double det = ab.Cross(ac);
            if (Math.Abs(det) < 1e-12) continue;
            var ap = p-t.A.XY; double u = ap.Cross(ac)/det, v = ab.Cross(ap)/det;
            if (u >= -1e-8 && v >= -1e-8 && u+v <= 1+1e-8)
            { double z = t.A.Z + u*(t.B.Z-t.A.Z)+v*(t.C.Z-t.A.Z); result = result.HasValue ? Math.Max(result.Value,z) : z; }
        }
        elevation=result??0;return result.HasValue;
    }
    public (V3 Point, bool Cut) Daylight(V3 edge, V2 outward, double cutRatio, double fillRatio, double maxDistance)
    {
        if (cutRatio <= 0 || fillRatio <= 0 || maxDistance <= 0) throw new ArgumentException("Positive daylight ratios and search distance required.");
        bool cut = Elevation(edge.XY) > edge.Z;
        double slope = cut ? 1/cutRatio : -1/fillRatio;
        double F(double d) => edge.Z+slope*d-Elevation(edge.XY+outward.Unit*d);
        double a=0, fa=F(0);
        for (double b=Math.Min(0.25,maxDistance); ; b=Math.Min(b+0.25,maxDistance))
        {
            double fb=F(b);
            if (fa*fb<=0)
            {
                double lo=a,hi=b;
                for(int i=0;i<40;i++) { double mid=(lo+hi)/2; if(F(lo)*F(mid)<=0) hi=mid; else lo=mid; }
                double d=(lo+hi)/2; var xy=edge.XY+outward.Unit*d; return (new(xy.X,xy.Y,edge.Z+slope*d),cut);
            }
            if(b>=maxDistance) break; a=b; fa=fb;
        }
        throw new ArgumentException("Daylight did not intersect within maximum search distance.");
    }
}
