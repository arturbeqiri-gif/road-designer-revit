using Autodesk.Revit.DB;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.Persistence;
namespace RoadDesigner.Revit.GeometryCreation;

public static class RoadGeometryDeletion
{
    public static HashSet<ElementId> KnownElements(Document doc,IEnumerable<RoadDefinition> owners)
    {
        var allowed=new HashSet<ElementId>();
        foreach(var owner in owners)
        {
            foreach(var id in RoadStore.Owned(doc,owner))
            {
                allowed.Add(id);
                if(doc.GetElement(id) is Floor floor&&doc.GetElement(floor.SketchId) is Sketch sketch)
                {allowed.Add(sketch.Id);allowed.Add(sketch.SketchPlane.Id);foreach(var child in sketch.GetAllElements())allowed.Add(child);}
            }
            foreach(var uid in owner.GeneratedAuxiliaryUniqueIds.Concat(owner.GeneratedComponents.SelectMany(c=>c.OwnedDependentUniqueIds)))if(doc.GetElement(uid) is { } element)allowed.Add(element.Id);
        }
        return allowed;
    }
    // Probe and roll back before touching the actual model, including migration from old Floor builds.
    public static int Delete(Document doc,ICollection<ElementId> ids,HashSet<ElementId> allowed)
    {
        if(ids.Count==0)return 0;
        ICollection<ElementId> expected;
        using(var probe=new SubTransaction(doc)){probe.Start();try{expected=doc.Delete(ids).ToList();}finally{probe.RollBack();}}
        int internalCount=0;var rejected=new List<string>();
        foreach(var id in expected)
        {
            if(allowed.Contains(id))continue;var element=doc.GetElement(id);
            // Revit's opaque, parameterless model-data records cannot be user geometry or annotations.
            // Earlier Floor releases did not register these commit-created native helper records.
            bool internalHelper=element!=null&&element.GetType()==typeof(Element)&&element.Category==null&&!element.ViewSpecific&&element.GetEntitySchemaGuids().Count==0&&element.GetOrderedParameters().Count==0;
            if(internalHelper){allowed.Add(id);internalCount++;}
            else rejected.Add(element==null?$"{id.Value} (unknown)":$"{id.Value} {element.GetType().Name} '{element.Name}'");
        }
        if(rejected.Count>0)throw new InvalidOperationException("Update was rolled back because these user elements depend on the generated road: "+string.Join("; ",rejected.Take(8))+". Detach those references or keep the current road.");
        var removed=doc.Delete(ids);if(removed.Any(id=>!allowed.Contains(id)))throw new InvalidOperationException("Revit changed the dependency set during replacement. The update was rolled back.");return internalCount;
    }
    public static bool PrepareDirectShapeMigration(Document doc,RoadDefinition road)
    {
        if(road.GeometryMode!=GeometryMode.DirectShape)return false;
        var required=road.GeneratedComponents.Where(c=>c.MustRemainFloor).Select(c=>c.UniqueId).ToHashSet();
        var floorIds=RoadStore.Owned(doc,road).Where(id=>doc.GetElement(id) is Floor floor&&!required.Contains(floor.UniqueId)).ToHashSet();
        var components=road.GeneratedComponents.Where(c=>doc.GetElement(c.UniqueId) is { } e&&floorIds.Contains(e.Id)).Select(c=>c.ComponentId).ToHashSet();
        road.PreservedComponentIds.RemoveAll(components.Contains);return floorIds.Count>0;
    }
}
