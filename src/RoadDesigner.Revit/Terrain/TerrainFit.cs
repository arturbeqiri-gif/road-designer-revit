using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Revit.GeometryCreation;
namespace RoadDesigner.Revit.Terrain;

internal static class TerrainFit
{
    public static void Apply(Document doc,Toposolid topo,RoadDefinition road,ComponentMesh component,
        Element element,Solid[] solids,List<TerrainTriangle> ground,List<GeneratedComponent> records,List<string> notes)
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
            if(topo.CanBeExcavatedBy(element.Id))
            {
                topo.ExcavateBy(element.Id);
                doc.Regenerate();
                notes.Add($"{component.Component}: native Toposolid excavation.");
            }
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
