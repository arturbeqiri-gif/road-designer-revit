using Autodesk.Revit.DB;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
namespace RoadDesigner.Revit.Services;

public sealed record RoadDeletionResult(int RemovedIntersections,int NeighborsNeedingUpdate);

public static class RoadLifecycle
{
    public static string ModelStatus(Document doc,RoadDefinition road)
    {
        var expected=road.GeneratedElementUniqueIds.Concat(road.GeneratedComponents.Select(c=>c.UniqueId)).Distinct().ToList();
        int present=RoadStore.Owned(doc,road).Count;
        if(present==0)return expected.Count>0||road.LastUpdated!=null?"Geometry missing — definition retained":"Draft — no generated geometry";
        int missing=expected.Count(uid=>doc.GetElement(uid)==null);
        return missing>0?$"Partly missing ({missing} components)":road.Status;
    }

    // Deliberately does not regenerate neighbors: deletion must also work when a
    // neighbor's model geometry or design is missing/invalid or manually edited.
    public static RoadDeletionResult Delete(Document doc,Guid roadId)
    {
        var stored=RoadStore.All(doc);var target=stored.SingleOrDefault(r=>r.Road.Id==roadId);
        if(target.Storage==null)return new(0,0);
        var junctions=JunctionStore.All(doc).Where(j=>j.Definition.RoadAId==roadId||j.Definition.RoadBId==roadId).ToList();
        var removedIds=junctions.Select(j=>j.Definition.Id).ToHashSet();
        var neighborIds=junctions.SelectMany(j=>new[]{j.Definition.RoadAId,j.Definition.RoadBId}).Where(id=>id!=roadId).ToHashSet();
        var survivors=stored.Where(r=>r.Road.Id!=roadId&&(neighborIds.Contains(r.Road.Id)||r.Road.JunctionCuts.Any(c=>removedIds.Contains(c.JunctionId)))).Select(r=>r.Road).ToList();
        var owners=new[]{target.Road}.Concat(junctions.Select(j=>j.Definition.GeneratedState)).ToList();
        var allowed=RoadGeometryDeletion.KnownElements(doc,owners);
        var ids=owners.SelectMany(r=>RoadStore.Owned(doc,r)).Append(target.Storage.Id).Concat(junctions.Select(j=>j.Storage.Id)).Distinct().ToList();
        allowed.UnionWith(ids);
        using var group=new TransactionGroup(doc,"Delete road and detach intersections");group.Start();
        try
        {
            using var tx=new Transaction(doc,"Delete owned road and connection data");tx.Start();
            RoadGeometryDeletion.Delete(doc,ids,allowed);
            foreach(var road in survivors)
            {
                road.JunctionCuts.RemoveAll(c=>removedIds.Contains(c.JunctionId));road.NeedsUpdate=true;
                road.GenerationNotes.Add($"Road '{target.Road.Name}' and its connections were deleted. Regenerate this road to restore the former junction gaps; existing neighbor geometry was retained.");
                RoadStore.Save(doc,road);
            }
            if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit rolled back road deletion.");
            if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Road deletion did not complete.");
            return new(junctions.Count,survivors.Count);
        }
        catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
    }
}
