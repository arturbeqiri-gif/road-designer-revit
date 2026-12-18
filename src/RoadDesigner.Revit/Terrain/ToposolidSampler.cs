using Autodesk.Revit.DB;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.VerticalProfile;
namespace RoadDesigner.Revit.Terrain;
public static class ToposolidSampler
{
    public static int Sample(Document doc,RoadDefinition road,bool allowGaps=false)
    {
        var surface=new TerrainSurface(Capture(doc,road));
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
        if(doc.GetElement(road.TerrainUniqueId) is not Toposolid topo)throw new InvalidOperationException("The selected Toposolid no longer exists. Recreate the road with an existing terrain.");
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
        if(triangles.Count==0)throw new InvalidOperationException("Toposolid has no usable top-face mesh.");
        return triangles;
    }
}
