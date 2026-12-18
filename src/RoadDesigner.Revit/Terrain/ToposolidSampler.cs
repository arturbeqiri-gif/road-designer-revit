using Autodesk.Revit.DB;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.VerticalProfile;
namespace RoadDesigner.Revit.Terrain;
public static class ToposolidSampler
{
    public static Toposolid? Resolve(Document doc,RoadDefinition road)=>
        string.IsNullOrWhiteSpace(road.TerrainUniqueId)?null:doc.GetElement(road.TerrainUniqueId) as Toposolid;

    public static void Initialize(Document doc,RoadDefinition road,RoadDefinition? trunk=null)
    {
        road.Profile.Points=[new(){Station=0},new(){Station=road.Length}];
        Sample(doc,road,allowGaps:true);
        var valid=road.Ground.Where(p=>p.IsAvailable).ToList();
        double fallback=Metric.ToMetres(doc.ActiveView?.GenLevel?.ProjectElevation??0);
        double? joint=null;
        if(trunk!=null)
        {
            var ends=new[]{0d,road.Length};
            double best=double.MaxValue;
            foreach(double s in CorridorBuilder.Stations(trunk))
            foreach(double end in ends)
            {
                double distance=(trunk.Alignment.At(s).Point+trunk.Origin.XY-road.Alignment.At(end).Point-road.Origin.XY).Length;
                if(distance>=best)continue;
                best=distance;joint=end;fallback=trunk.Profile.ElevationAt(s);
            }
        }
        foreach(var p in road.Profile.Points)
            p.Elevation=p.Station==joint?fallback:valid.MinBy(g=>Math.Abs(g.Station-p.Station))?.Elevation??fallback;
    }

    public static int Sample(Document doc,RoadDefinition road,bool allowGaps=false)
    {
        return Sample(Capture(doc,road),road,allowGaps);
    }
    public static int Sample(List<TerrainTriangle> triangles,RoadDefinition road,bool allowGaps)
    {
        var surface=new TerrainSurface(triangles);
        var samples=new List<GroundPoint>();
        foreach(double s in CorridorBuilder.Stations(road))
        {
            var p=road.Alignment.At(s).Point;bool available=surface.TryElevation(p,out double z);
            if(!available&&!allowGaps)throw new ArgumentException($"Road '{road.Name}' has no terrain at station {Metric.Station(road.StartingStation+s)} (local XY {p.X:F2}, {p.Y:F2} m). Extend/select the terrain or adjust the alignment.");
            samples.Add(new(){Station=s,Elevation=z,IsAvailable=available});
        }
        road.Ground=samples;return samples.Count(p=>!p.IsAvailable);
    }
    public static List<TerrainTriangle> Capture(Document doc,RoadDefinition road)
    {
        if(Resolve(doc,road) is not { } topo)return [];
        var triangles=new List<TerrainTriangle>();
        foreach(var reference in HostObjectUtils.GetTopFaces(topo))
        {
            if(topo.GetGeometryObjectFromReference(reference) is not Face face)continue;
            var mesh=face.Triangulate(1);
            for(int i=0;i<mesh.NumTriangles;i++)
            {
                var t=mesh.get_Triangle(i);V3 P(int j){var p=t.get_Vertex(j);return new(Metric.ToMetres(p.X)-road.Origin.X,Metric.ToMetres(p.Y)-road.Origin.Y,Metric.ToMetres(p.Z));}
                triangles.Add(new(P(0),P(1),P(2)));
            }
        }

        return triangles;
    }
}
