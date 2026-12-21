using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.CrossSection;
namespace RoadDesigner.Core.Corridor;

public sealed class ComponentMesh
{
    public List<double> RowStations { get; } = [];
    public List<int> ParkingRowStarts { get; } = [];
    public Guid ComponentId { get; set; }
    public ComponentType Type { get; set; }
    public double Thickness { get; set; }
    public bool HasVariableThickness { get; set; }
    public bool RequiresFloor { get; set; }
    public List<Guid> SourceComponentIds { get; set; } = [];
    public List<int> StartSectionIndices { get; set; } = [];
    public List<int> EndSectionIndices { get; set; } = [];
    public int PatchTopVertexCount { get; set; }
    public List<int> PatchBoundary { get; set; } = [];
    public string Component { get; set; } = "";
    public string Material { get; set; } = "";
    public double Start { get; set; }
    public double End { get; set; }
    public List<V3> Vertices { get; } = [];
    public List<(int A, int B, int C)> Faces { get; } = [];
    public double Volume => Math.Abs(Faces.Sum(f => Vertices[f.A].Dot(Vertices[f.B].Cross(Vertices[f.C])) / 6));
    public double SurfaceArea { get; set; }
    public IEnumerable<V3> SectionVertices(bool end)=>(end?EndSectionIndices:StartSectionIndices).Select(i=>Vertices[i]);
}
public static class CorridorBuilder
{
    public static List<double> Stations(RoadDefinition r)
    {
        var values = new SortedSet<double> { 0, r.Length };
        foreach(var cut in r.JunctionCuts){values.Add(cut.Start);values.Add(cut.End);}
        var fixedStations=new SortedSet<double>(values);
        var breaks=new SortedSet<double>();
        foreach(var zone in r.ParkingZones)
        {
            fixedStations.UnionWith([zone.Start,zone.Start+zone.Transition,zone.End-zone.Transition,zone.End]);
            int count=(int)Math.Ceiling(zone.Transition/.75);
            for(int i=1;i<count;i++){
                double d=zone.Transition*i/count;
                values.Add(zone.Start+d);values.Add(zone.End-d);
            }
        }
        foreach(var p in r.Controls)
        {
            fixedStations.Add(p.Station-p.Half);
            fixedStations.Add(p.Station+p.Half);
            breaks.Add(Math.Max(0,p.Start));breaks.Add(Math.Min(r.Length,p.End));
            void Sample(double from,double to)
            {
                from=Math.Max(0,from);to=Math.Min(r.Length,to);
                int n=p.Smooth?12:1;
                for(int i=0;i<=n;i++)values.Add(from+(to-from)*i/n);
            }
            Sample(p.Start,p.Station-p.Half);
            Sample(p.Station+p.Half,p.End);
        }
        double start = 0;
        foreach (var s in r.Alignment.Segments)
        {
            double step = s.IsArc ? Math.Min(r.Sampling.CurveInterval, Math.Sqrt(8 * s.Radius * r.Sampling.ChordTolerance)) : r.Sampling.Interval;
            int n = (int)Math.Ceiling(s.Length / step);
            if (n > 100000) throw new ArgumentException("Too many sampling stations.");
            for (int i = 0; i <= n; i++) values.Add(start + s.Length * i / n);
            start += s.Length;
            breaks.Add(start);
        }
        foreach (var p in r.Profile.Points)
        {
            values.Add(p.Station);
            fixedStations.Add(p.Station);
            if (p.CurveLength > 0)
            {
                breaks.Add(p.Station-p.CurveLength/2);breaks.Add(p.Station+p.CurveLength/2);
                int n = (int)Math.Ceiling(p.CurveLength / Math.Min(1, r.Sampling.CurveInterval));
                for (int i = 0; i <= n; i++) values.Add(p.Station - p.CurveLength / 2 + p.CurveLength * i / n);
            }
        }
        // A chunk boundary or regular sample must not create a sliver next to an edit.
        var accepted=new SortedSet<double>();
        double left=r.Section.Left.Sum(c=>c.Width),right=r.Section.Right.Sum(c=>c.Width);
        bool Near(double a,double b,double threshold)
        {
            if(Math.Abs(a-b)<threshold)return true;
            if(Math.Abs(a-b)>1)return false;
            return (r.Alignment.Offset(a,left)-r.Alignment.Offset(b,left)).Length<threshold||
                   (r.Alignment.Offset(a,-right)-r.Alignment.Offset(b,-right)).Length<threshold;
        }
        void Include(double value,double threshold)
        {
            double d=Math.Clamp(value,0,r.Length);
            if(accepted.Contains(d))return;
            foreach(var other in accepted.GetViewBetween(d-1,d+1))
                if(Near(other,d,threshold))return;
            accepted.Add(d);
        }
        accepted.Add(0);accepted.Add(r.Length);
        foreach(var cut in r.JunctionCuts){accepted.Add(cut.Start);accepted.Add(cut.End);}
        foreach(var d in fixedStations)Include(d,.001);
        foreach(var d in breaks)Include(d,.025);
        for(double d=r.Sampling.ChunkLength;d<r.Length;d+=r.Sampling.ChunkLength)Include(d,.05);
        foreach(var d in values)Include(d,.05);
        return accepted.ToList();




    }
    public static List<ComponentMesh> Build(RoadDefinition r,bool combineCarriageway=true)
    {
        r.Validate(); var stations = Stations(r);
        double width = Math.Max(r.Section.Left.Sum(c => c.Width), r.Section.Right.Sum(c => c.Width));
        if (r.Alignment.Segments.Any(s => s.IsArc && s.Radius <= width + 0.1)) throw new ArgumentException("Road width exceeds the inside curve radius.");
        foreach (double offset in new[] { -width, width })
            for (int i = 0; i < stations.Count - 1; i++)
                for (int j = i + 2; j < stations.Count - 1; j++)
                    if (Alignment.HorizontalAlignment.Intersects(r.Alignment.Offset(stations[i], offset), r.Alignment.Offset(stations[i+1], offset), r.Alignment.Offset(stations[j], offset), r.Alignment.Offset(stations[j+1], offset)))
                        throw new ArgumentException("Road offset self-intersection. Increase curve radius or reduce section width.");
        var meshes = new List<ComponentMesh>();
        foreach (var (components, sign, side) in new[] { (r.Section.Left, 1, "Left"), (r.Section.Right, -1, "Right") })
        {
            bool left=sign==1;
            var parking=r.ParkingZones.Where(p=>p.Left==left).ToArray();
            int pavement=ParkingZone.Pavement(r,left).Count;
            double pavementWidth=components.Take(pavement).Sum(c=>c.Width);
            var roadside=new ParkingRoadside(r,left,pavementWidth,parking);
            var frames=parking.Length==0?[]:stations.Select(roadside.At).ToArray();
            if(parking.Length!=0)
            {
                double edge=components.Sum(c=>c.Width);
                double from=0;
                foreach(var segment in r.Alignment.Segments)
                {
                    double to=from+segment.Length;
                    if(segment.IsArc&&Math.Sign(segment.Sweep)==sign&&parking.Any(z=>z.Start<to&&z.End>from&&
                        segment.Radius<=edge+Math.Max(z.WidthAt(from),Math.Max(z.WidthAt(to),
                            z.WidthAt(Math.Clamp((z.Start+z.End)/2,from,to))))+.1))
                        throw new ArgumentException("The parking zone is too wide for the inside curve. Reduce its depth or move it.");
                    from=to;
                }
                var outside=frames.Select(f=>f.Edge+f.Normal*(edge-pavementWidth)).ToList();
                for(int i=0;i<outside.Count-1;i++)for(int j=i+2;j<outside.Count-1;j++)
                    if(Alignment.HorizontalAlignment.Intersects(outside[i],outside[i+1],outside[j],outside[j+1]))
                        throw new ArgumentException("The widened parking edge crosses itself. Change the zone or curve.");
            }
            double offset=0;
            for(int componentIndex=0;componentIndex<components.Count;componentIndex++)
            {
                var c=components[componentIndex];
                bool outsideParking=parking.Length>0&&componentIndex>=pavement;
                bool Paved(int k)=>c.Type==ComponentType.GreenStrip&&r.Controls.Any(p=>p.Driveway&&p.Left==(sign==1)&&Math.Abs((stations[k]+stations[k+1])/2-p.Station)<p.Half);
                int begin = 0;
                while (begin < stations.Count - 1)
                {
                    bool Blocked(int k)=>r.JunctionCuts.Any(cut=>(stations[k]+stations[k+1])/2>cut.Start-1e-8&&(stations[k]+stations[k+1])/2<cut.End+1e-8);
                    if(Blocked(begin)){begin++;continue;}
                    int end = begin + 1;
                    while (end < stations.Count - 1 && stations[end] < stations[begin] + r.Sampling.ChunkLength - 1e-6&&!Blocked(end)&&Paved(begin)==Paved(end)) end++;
                    var mesh = new ComponentMesh { ComponentId=c.Id, Type=c.Type, Thickness=c.Thickness, Component = $"{side} {c.Type}", Material = c.Material, Start = stations[begin], End = stations[end],
                        RequiresFloor=outsideParking&&roadside.Affects(stations[begin],stations[end])&&c.Type is ComponentType.Curb or ComponentType.Gutter or ComponentType.Sidewalk };
                    if(Paved(begin)){mesh.Material="Road Designer - Driveway";mesh.Component=side+" driveway";mesh.Type=ComponentType.Shoulder;}
                    for (int i = begin; i <= end; i++)
                    {
                        double d = stations[i], z = r.Profile.ElevationAt(d);
                        mesh.RowStations.Add(d);
                        double rise=outsideParking?frames[i].Rise:0;
                        var a=outsideParking?frames[i].Edge+frames[i].Normal*(offset-pavementWidth):r.Alignment.Offset(d,sign*offset);
                        var b=outsideParking?frames[i].Edge+frames[i].Normal*(offset-pavementWidth+c.Width):r.Alignment.Offset(d,sign*(offset+c.Width));
                        var (inner,outer)=Site.Heights(r,sign==1,c,d);
                        double za=z+inner+rise,zb=z+outer+rise;
                        mesh.Vertices.AddRange([new(a.X,a.Y,za), new(b.X,b.Y,zb), new(b.X,b.Y,zb-c.Thickness), new(a.X,a.Y,za-c.Thickness)]);
                        if (i > begin)
                        {
                            int k = (i - begin) * 4;
                            for (int q = 0; q < 4; q++)
                            { int t = (q + 1) % 4; mesh.Faces.Add((k-4+q,k-4+t,k+t)); mesh.Faces.Add((k-4+q,k+t,k+q)); }
                            mesh.SurfaceArea += Area(mesh.Vertices[k-4],mesh.Vertices[k-3],mesh.Vertices[k+1]) + Area(mesh.Vertices[k-4],mesh.Vertices[k+1],mesh.Vertices[k]);
                        }
                    }
                    int last = mesh.Vertices.Count - 4;
                    mesh.SourceComponentIds=[c.Id];mesh.StartSectionIndices=[0,1,2,3];mesh.EndSectionIndices=[last,last+1,last+2,last+3];
                    mesh.Faces.AddRange([(0,2,1),(0,3,2),(last,last+1,last+2),(last,last+2,last+3)]);
                    double signed = mesh.Faces.Sum(f => mesh.Vertices[f.A].Dot(mesh.Vertices[f.B].Cross(mesh.Vertices[f.C])));
                    if (signed < 0) for (int i = 0; i < mesh.Faces.Count; i++) { var f = mesh.Faces[i]; mesh.Faces[i] = (f.A,f.C,f.B); }
                    if (mesh.Volume <= 1e-8) throw new ArgumentException("Degenerate corridor component.");
                    meshes.Add(mesh); begin = end;
                }
                offset+=c.Width;
            }
        }
        foreach(var line in r.Markings)meshes.AddRange(line.Build(r,stations));
        foreach(var zone in r.ParkingZones)meshes.AddRange(ParkingGeometry.Build(r,zone,stations));
        return combineCarriageway?CarriagewayCombiner.Combine(r,meshes):meshes;
    }
    private static double Area(V3 a, V3 b, V3 c) => (b-a).Cross(c-a).Length / 2;
}
