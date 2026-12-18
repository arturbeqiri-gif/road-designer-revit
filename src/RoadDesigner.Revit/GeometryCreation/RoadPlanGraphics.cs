using Autodesk.Revit.DB;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.Persistence;
namespace RoadDesigner.Revit.GeometryCreation;

public static class RoadPlanGraphics
{
    public static void SetOutline(DirectShape shape,RoadDefinition road,ComponentMesh mesh)
    {
        XYZ Point(V2 p)=>new(Metric.ToFeet(p.X+road.Origin.X),Metric.ToFeet(p.Y+road.Origin.Y),0);
        var curves=PlanOutline.FromMesh(mesh).Where(e=>Metric.ToFeet((e.End-e.Start).Length)>shape.Document.Application.ShortCurveTolerance)
            .Select(e=>(GeometryObject)Line.CreateBound(Point(e.Start),Point(e.End))).ToList();
        if(curves.Count==0)throw new InvalidOperationException("No usable road plan outline for "+mesh.Component);
        shape.SetShape(curves,DirectShapeTargetViewType.Plan);
    }
    public static int CleanAll(Document doc)
    {
        var owners=RoadStore.All(doc).Select(r=>r.Road.Id).Concat(JunctionStore.All(doc).Select(j=>j.Definition.Id)).ToHashSet();
        var elements=new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(e=>ComponentOwnership.RoadId(e) is { } id&&owners.Contains(id)).ToList();
        using var tx=new Transaction(doc,"Clean road plan outlines");tx.Start();
        foreach(var shape in elements)SetOutlineFromSolid(shape);
        if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Plan graphics update was rolled back.");return elements.Count;
    }
    public static void SetOutlineFromSolid(DirectShape shape)
    {
        var edges=new Dictionary<string,(XYZ A,XYZ B,int Count)>();
        string Key(XYZ p)=>$"{Math.Round(p.X,6):F6}/{Math.Round(p.Y,6):F6}/{Math.Round(p.Z,6):F6}";
        using var options=new Options();
        foreach(var solid in shape.get_Geometry(options).OfType<Solid>())
            foreach(Face face in solid.Faces)
            {
                var bounds=face.GetBoundingBox();var normal=face.ComputeNormal(new UV((bounds.Min.U+bounds.Max.U)/2,(bounds.Min.V+bounds.Max.V)/2));
                if(normal.Z<=1e-6)continue;
                foreach(EdgeArray loop in face.EdgeLoops)foreach(Edge edge in loop)
                {
                    var points=edge.Tessellate();
                    for(int i=1;i<points.Count;i++)
                    {
                        var a=points[i-1];var b=points[i];string ka=Key(a),kb=Key(b);string key=string.CompareOrdinal(ka,kb)<0?ka+"|"+kb:kb+"|"+ka;
                        if(edges.TryGetValue(key,out var existing))edges[key]=(existing.A,existing.B,existing.Count+1);else edges[key]=(a,b,1);
                    }
                }
            }
        var curves=new List<GeometryObject>();
        foreach(var edge in edges.Values.Where(e=>e.Count==1))
        {
            var a=new XYZ(edge.A.X,edge.A.Y,0);var b=new XYZ(edge.B.X,edge.B.Y,0);
            if(a.DistanceTo(b)>shape.Document.Application.ShortCurveTolerance)curves.Add(Line.CreateBound(a,b));
        }
        if(curves.Count==0)throw new InvalidOperationException($"No valid top outline found on '{shape.Name}'. Its geometry was not changed.");
        shape.SetShape(curves,DirectShapeTargetViewType.Plan);
    }
}
