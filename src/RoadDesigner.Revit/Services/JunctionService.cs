using Autodesk.Revit.DB;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.GeometryCreation;
namespace RoadDesigner.Revit.Services;

public static class JunctionService
{
    public static JunctionNetworkPlan Preview(IEnumerable<RoadDefinition> roads,IEnumerable<JunctionDefinition> junctions,JunctionDefinition replacement)
    {
        var saved=junctions.ToList();
        replacement=JunctionNetwork.AttachBranch(replacement,saved);
        var definitions=saved.Where(j=>j.Id!=replacement.Id).Append(replacement);
        return JunctionNetwork.Build(roads,definitions,replacement.ConnectedRoadIds());
    }
    public static void Apply(Document doc,JunctionDefinition? replacement=null,RoadDefinition? editedRoad=null,Guid? deleteId=null,ManualEditResolution resolution=ManualEditResolution.RequireChoice)
    {
        var roads=RoadStore.All(doc).Select(x=>x.Road).ToList();var junctions=JunctionStore.All(doc).Select(x=>x.Definition).ToList();var removed=junctions.SingleOrDefault(j=>j.Id==deleteId);
        if(editedRoad!=null){roads.RemoveAll(r=>r.Id==editedRoad.Id);roads.Add(RoadJson.Clone(editedRoad));}
        if(replacement!=null){
            replacement=JunctionNetwork.AttachBranch(replacement,junctions);
            var previous=junctions.SingleOrDefault(j=>j.Id==replacement.Id);
            if(previous!=null&&!new HashSet<Guid>{previous.RoadAId,previous.RoadBId}.SetEquals(new[]{replacement.RoadAId,replacement.RoadBId}))
                throw new InvalidOperationException("Create a new intersection to connect different roads; existing connections cannot be reassigned.");
            var copy=RoadJson.Clone(replacement);
            if(previous!=null){
                copy.GeneratedState=RoadJson.Clone(previous.GeneratedState);
                copy.AdditionalRoadIds=previous.AdditionalRoadIds.Union(copy.AdditionalRoadIds).ToList();
            }
            junctions.RemoveAll(j=>j.Id==replacement.Id);junctions.Add(copy);
        }
        if(deleteId!=null){if(removed==null)throw new InvalidOperationException("Intersection no longer exists.");junctions.RemoveAll(j=>j.Id==deleteId);foreach(var r in roads)r.JunctionCuts.RemoveAll(c=>c.JunctionId==deleteId);}
        var seeds=(replacement??removed)?.ConnectedRoadIds()??(editedRoad!=null?[editedRoad.Id]:throw new ArgumentException("No intersection or road was requested."));
        var plan=JunctionNetwork.Build(roads,junctions,seeds);
        if(replacement?.OutputMode is { } requested)foreach(var road in plan.Roads)road.GeometryMode=requested;
        foreach(var junction in plan.Junctions)junction.Definition.GeneratedState.GeometryMode=plan.Roads.Single(r=>r.Id==junction.Definition.RoadAId).GeometryMode;
        var owners=plan.Roads.Concat(plan.Junctions.Select(j=>j.Definition.GeneratedState)).Concat(removed!=null?[removed.GeneratedState]:Array.Empty<RoadDefinition>()).ToList();
        var replacementScope=RoadGeometryDeletion.KnownElements(doc,owners);
        foreach(var owner in owners)RoadGeometryDeletion.PrepareDirectShapeMigration(doc,owner);
        if(owners.Any(r=>r.PreservedComponentIds.Count>0))throw new InvalidOperationException("A connected road/intersection has protected manual components. Clear its protection before changing junction geometry; a frozen slab cannot be trimmed safely.");
        var modified=owners.SelectMany(r=>ComponentOwnership.Modified(doc,r)).ToList();
        if(modified.Count>0&&resolution!=ManualEditResolution.Overwrite)throw new ManualEditConflict(modified);
        var annotations=SpotDimensionRehost.Capture(doc,owners.SelectMany(r=>RoadStore.Owned(doc,r)));replacementScope.UnionWith(annotations.AllowedIds);
        // All definitions and model replacements form one undo/rollback unit.
        using var group=new TransactionGroup(doc,"Apply connected road network");group.Start();
        try
        {
            using(var clear=new Transaction(doc,"Remove previous junction patches")){clear.Start();foreach(var item in plan.Junctions)if(item.Definition.GeneratedState.Id==item.Definition.Id)RoadGeometryDeletion.Delete(doc,RoadStore.Owned(doc,item.Definition.GeneratedState),replacementScope);if(removed!=null)RoadGeometryDeletion.Delete(doc,RoadStore.Owned(doc,removed.GeneratedState),replacementScope);if(clear.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not replace previous junction geometry.");}
            foreach(var road in plan.Roads)RoadGenerator.Generate(doc,road,resolution,replacementScope:replacementScope,annotationSession:annotations);
            foreach(var item in plan.Junctions)
            {
                var j=item.Definition;var owner=RoadJson.Clone(j.GeneratedState);owner.Id=j.Id;owner.Name=j.Name;owner.Origin=new V3(j.Center.X,j.Center.Y,0);owner.GeometryMode=plan.Roads.Single(r=>r.Id==j.RoadAId).GeometryMode;
                RoadGenerator.Generate(doc,owner,resolution,item.Meshes,false,replacementScope,annotationSession:annotations);owner.GenerationNotes.Add($"Junction pavement maximum triangle slope: {item.MaximumSurfaceSlopePercent:F2}%.");j.GeneratedState=owner;j.LastUpdated=DateTimeOffset.Now;
            }
            int restored=annotations.Restore(doc,plan.Roads.Concat(plan.Junctions.Select(j=>j.Definition.GeneratedState)));
            using(var tx=new Transaction(doc,"Save intersection network"))
            {
                tx.Start();foreach(var item in plan.Junctions)JunctionStore.Save(doc,item.Definition);
                if(restored>0)foreach(var road in plan.Roads){road.GenerationNotes.Add($"{restored} user spot annotation(s) reattached after network regeneration.");RoadStore.Save(doc,road);}
                if(removed!=null)JunctionStore.DeleteDefinition(doc,removed.Id);
                if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not store the intersection definitions.");
            }
            if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Intersection network did not commit.");
        }
        catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
    }
}
