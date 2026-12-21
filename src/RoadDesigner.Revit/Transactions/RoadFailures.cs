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
            // Road generation can overlap terrain even when no excavation host is assigned.
            var floors=failure.GetFailingElementIds().Concat(failure.GetAdditionalElementIds())
                .Select(id=>doc.GetElement(id)).OfType<Floor>().ToList();
            if(floors.Count>0&&floors.All(floor=>ComponentOwnership.RoadId(floor)==roadId))
            {accessor.DeleteWarning(failure);ExpectedTerrainOverlaps++;}
        }
        return FailureProcessingResult.Continue;
    }
}
