using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Revit.GeometryCreation;
namespace RoadDesigner.Revit.Terrain;

internal static class TerrainFit
{
    internal record Cut(ElementId Id,string Name,double Start,double End);

    // A rejected Boolean must not invalidate otherwise editable road slabs.
    public static void Excavate(Document doc,Toposolid topo,Guid owner,List<Cut> cuts,List<string> notes)
    {
        if(cuts.Count==0)return;
        bool TryGroup(IEnumerable<Cut> group)
        {
            using var tx=new Transaction(doc,"Excavate road footprint");
            tx.Start();
            var failures=new Transactions.RoadFailures(doc,owner,topo.Id);
            tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true).SetFailuresPreprocessor(failures));
            foreach(var cut in group)
            {
                if(!topo.CanBeExcavatedBy(cut.Id)){tx.RollBack();return false;}
                topo.ExcavateBy(cut.Id);
            }
            if(tx.Commit()==TransactionStatus.Committed)return true;
            if(failures.TerrainCutFailed)return false;
            throw new InvalidOperationException("Revit could not commit the road excavation.");
        }
        if(TryGroup(cuts)||cuts.Count>1&&TryGroup(cuts.AsEnumerable().Reverse()))
        {
            notes.Add($"Native Toposolid excavation with {cuts.Count} Floors.");
            return;
        }
        if(cuts.Count==1)
        {
            var c=cuts[0];
            notes.Add($"Uncut terrain: {c.Name}, {c.Start:F2} to {c.End:F2} m. Inspect the overlap in section.");
            return;
        }
        int mid=cuts.Count/2;
        Excavate(doc,topo,owner,cuts.GetRange(0,mid),notes);
        Excavate(doc,topo,owner,cuts.GetRange(mid,cuts.Count-mid),notes);
    }

    public static void Apply(Document doc,Toposolid topo,RoadDefinition road,ComponentMesh component,
        Element element,Solid[] solids,List<TerrainTriangle> ground,List<GeneratedComponent> records,List<string> notes,List<Cut> cuts)
    {
        var contact=new TerrainContact();
        foreach(var solid in solids)
        foreach(Face face in solid.Faces)
        {
            var mesh=face.Triangulate(1);
            for(int i=0;i<mesh.NumTriangles;i++)
            {
                var t=mesh.get_Triangle(i);
                V3 P(int j)
                {
                    var p=t.get_Vertex(j);
                    return new(Metric.ToMetres(p.X)-road.Origin.X,Metric.ToMetres(p.Y)-road.Origin.Y,Metric.ToMetres(p.Z));
                }
                var a=P(0);var b=P(1);var c=P(2);
                if((b-a).Cross(c-a).Z< -1e-10)contact.Add(new(a,b,c),ground);
            }
        }
        if(contact.NeedsCut)
        {
            if(element is Floor)cuts.Add(new(element.Id,component.Component,component.Start,component.End));
            else notes.Add($"{component.Component} at {component.Start:F2} m: Revit cannot excavate with this element. Check overlap or use editable Floors.");
        }
        if(contact.Fill.Count==0)return;
        var material=topo.GetMaterialIds(false).FirstOrDefault()??ElementId.InvalidElementId;
        var parts=new List<GeometryObject>();
        int skipped=0;
        foreach(var polygon in contact.Fill)
        {
            using var builder=new TessellatedShapeBuilder();
            builder.OpenConnectedFaceSet(true);
            XYZ Point(V3 p)=>new(Metric.ToFeet(p.X+road.Origin.X),Metric.ToFeet(p.Y+road.Origin.Y),Metric.ToFeet(p.Z));
            void Add(IEnumerable<V3> points)
            {
                var vertices=new List<XYZ>();
                foreach(var point in points.Select(Point))
                    if(!vertices.Any(v=>v.DistanceTo(point)<1e-6))vertices.Add(point);
                if(vertices.Count>=3)builder.AddFace(new TessellatedFace(vertices,material));
            }
            Add(polygon.Select(p=>p.Top));
            Add(polygon.Select(p=>p.Bottom).Reverse());
            for(int i=0;i<polygon.Count;i++)
            {
                var a=polygon[i];var b=polygon[(i+1)%polygon.Count];
                Add([a.Bottom,b.Bottom,b.Top,a.Top]);
            }
            builder.CloseConnectedFaceSet();
            builder.Target=TessellatedShapeBuilderTarget.AnyGeometry;
            builder.Fallback=TessellatedShapeBuilderFallback.Mesh;
            builder.Build();
            var shapes=builder.GetBuildResult().GetGeometricalObjects().OfType<Solid>().Where(s=>s.Volume>0).ToArray();
            if(shapes.Length==0)skipped++;
            parts.AddRange(shapes);
        }
        if(skipped>0)notes.Add($"{component.Component}: {skipped} fill fragments could not form solids.");
        if(parts.Count==0)return;
        var fill=DirectShape.CreateElement(doc,new ElementId(BuiltInCategory.OST_GenericModel));
        fill.ApplicationId=RoadDesigner.Revit.Persistence.RoadStore.ApplicationId;
        fill.ApplicationDataId=road.Id.ToString();
        fill.Name=road.Name+" - Ground fill - "+component.Component;
        fill.SetShape(parts);
        var entity=new Entity(ComponentOwnership.Schema);
        entity.Set("Json",RoadJson.Write(new{RoadId=road.Id,ComponentId=component.ComponentId,Component="Ground fill"}));
        fill.SetEntity(entity);
        doc.Regenerate();
        records.Add(new(){UniqueId=fill.UniqueId,ComponentId=component.ComponentId,SourceComponentIds=component.SourceComponentIds.ToList(),
            Name=fill.Name,GeometrySignature=ComponentOwnership.Signature(fill)});
    }
}
