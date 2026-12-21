using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Corridor;
namespace RoadDesigner.Core.Junctions;

public sealed class JunctionDefinition
{
    public const int MultiRoadVersion=2;
    public int Version { get; set; }=1;
    public Guid Id { get; set; }=Guid.NewGuid();
    public string Name { get; set; }="Intersection 01";
    public Guid RoadAId { get; set; }
    public Guid RoadBId { get; set; }
    public List<Guid> AdditionalRoadIds { get; set; } = [];
    public IEnumerable<Guid> ConnectedRoadIds()=>new[]{RoadAId,RoadBId}.Concat(AdditionalRoadIds);
    public bool ContainsRoad(Guid id)=>id==RoadAId||id==RoadBId||AdditionalRoadIds.Contains(id);
    public V2 Center { get; set; }
    public double StationA { get; set; }
    public double StationB { get; set; }
    public double Setback { get; set; }=25;
    public double CurbRadius { get; set; }=6;
    public double EndpointSnap { get; set; }=1;
    public bool MatchBranchElevation { get; set; }=true;
    public bool AutoFitApproaches { get; set; }=true;
    public bool TrimShortBranchOverrun { get; set; }=true;
    public List<string> DesignNotes { get; set; } = [];
    public GeometryMode? OutputMode { get; set; }
    public double MaximumElevationDifference { get; set; }=0.25;
    public RoadDefinition GeneratedState { get; set; }=new();
    public DateTimeOffset? LastUpdated { get; set; }
}
public readonly record struct JunctionCandidate(V2 Center,double StationA,double StationB)
{
    public override string ToString()=>$"A {Metric.Station(StationA)} / B {Metric.Station(StationB)}";
}
public sealed class JunctionPlan
{
    public required JunctionDefinition Definition { get; init; }
    public required List<ComponentMesh> Meshes { get; init; }
    public required Dictionary<Guid,JunctionCut> Cuts { get; init; }
    internal Dictionary<Guid,(double Station,double Start,double End)> MinimumCuts { get; init; } = [];
    public int ArmCount { get; init; }
    public string Kind { get; init; }="";
    public double MaximumSurfaceSlopePercent { get; init; }
    public double EffectiveSetback { get; init; }
}
