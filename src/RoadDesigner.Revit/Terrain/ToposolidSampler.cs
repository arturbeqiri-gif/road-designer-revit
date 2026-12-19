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
        double elevation=Metric.ToMetres(doc.ActiveView?.GenLevel?.ProjectElevation??0);
        if(trunk!=null){
            var nearest=new[]{0d,road.Length}.Select(end=>Core.Junctions.JunctionFinder.Project(trunk,road.Alignment.At(end).Point+road.Origin.XY)).MinBy(hit=>hit.Distance);
            elevation=trunk.Profile.ElevationAt(nearest.Station);
        }
        foreach(var point in road.Profile.Points)point.Elevation=elevation;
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
        return CaptureFaces(topo,road.Origin).ToList();
    }

    public static TerrainSurface DisplaySurface(Document doc)
    {
        IEnumerable<TerrainTriangle> Read(Document model,Transform transform)=>
            new FilteredElementCollector(model).OfClass(typeof(Toposolid)).Cast<Toposolid>()
                .SelectMany(topo=>CaptureFaces(topo,default,transform));
        var faces=Read(doc,Transform.Identity).ToList();
        foreach(var link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            if(link.GetLinkDocument() is {} model)faces.AddRange(Read(model,link.GetTotalTransform()));
        return new TerrainSurface(faces);
    }
    static IEnumerable<TerrainTriangle> CaptureFaces(Toposolid topo,V3 origin,Transform? transform=null)
    {
        foreach(var reference in HostObjectUtils.GetTopFaces(topo))
        {
            if(topo.GetGeometryObjectFromReference(reference) is not Face face)continue;
            var mesh=face.Triangulate(1);
            for(int i=0;i<mesh.NumTriangles;i++)
            {
                var t=mesh.get_Triangle(i);V3 P(int j){var p=t.get_Vertex(j);if(transform!=null)p=transform.OfPoint(p);return new(Metric.ToMetres(p.X)-origin.X,Metric.ToMetres(p.Y)-origin.Y,Metric.ToMetres(p.Z));}
                yield return new(P(0),P(1),P(2));
            }
        }


    }
}
