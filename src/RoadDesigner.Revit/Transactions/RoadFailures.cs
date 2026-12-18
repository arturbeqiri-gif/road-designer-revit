using Autodesk.Revit.DB;
using RoadDesigner.Revit.GeometryCreation;
namespace RoadDesigner.Revit.Transactions;

public sealed class RoadFailures(Document doc,Guid roadId,ElementId terrainId):IFailuresPreprocessor
{
    public bool TerrainCutFailed {get;private set;}
    public int ExpectedTerrainOverlaps { get; private set; }
    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        foreach(var failure in accessor.GetFailureMessages())
        {
            if(failure.GetSeverity()==FailureSeverity.Error&&
                failure.GetFailureDefinitionId()==BuiltInFailures.CutFailures.CannotCutJoinedElement&&
                failure.GetFailingElementIds().Contains(terrainId))
            {
                TerrainCutFailed=true;
                return FailureProcessingResult.ProceedWithRollBack;
            }
            if(failure.GetSeverity()!=FailureSeverity.Warning||failure.GetFailureDefinitionId()!=BuiltInFailures.OverlapFailures.ToposolidFloorOverlap)continue;
            var ids=failure.GetFailingElementIds();
            if(ids.Contains(terrainId)&&ids.Any(id=>doc.GetElement(id) is Floor)&&ids.All(id=>id==terrainId||doc.GetElement(id) is Floor floor&&ComponentOwnership.RoadId(floor)==roadId))
            {accessor.DeleteWarning(failure);ExpectedTerrainOverlaps++;}
        }
        return FailureProcessingResult.Continue;
    }
}
