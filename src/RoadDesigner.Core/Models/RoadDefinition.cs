using System.Text.Json;
using System.Text.Json.Serialization;
using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.VerticalProfile;

namespace RoadDesigner.Core.Models;

public sealed class SamplingSettings
{
    public double Interval { get; set; } = 5;
    public double CurveInterval { get; set; } = 2;
    public double ChordTolerance { get; set; } = 0.01;
    public double ChunkLength { get; set; } = 50;
}
public sealed class RoadDefinition
{
    public const int ParkingSchemaVersion = 2;
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Road 01";
    public string TerrainUniqueId { get; set; } = "";
    public V3 Origin { get; set; }
    public double StartingStation { get; set; }
    public HorizontalAlignment Alignment { get; set; } = new();
    public DesignProfile Profile { get; set; } = new();
    public List<Corridor.Marking> Markings {get;set;}=[];
    public List<Corridor.ParkingZone> ParkingZones { get; set; } = [];
    public double Spacing { get; set; } = 10;
    public List<LocalSection> Controls { get; set; } = [];
    public TypicalSection Section { get; set; } = TypicalSection.Preset("Urban Road");
    public SamplingSettings Sampling { get; set; } = new();
    public List<GroundPoint> Ground { get; set; } = [];
    public List<string> GeneratedElementUniqueIds { get; set; } = [];
    public List<GeneratedComponent> GeneratedComponents { get; set; } = [];
    public List<string> GeneratedAuxiliaryUniqueIds { get; set; } = [];
    public List<Guid> PreservedComponentIds { get; set; } = [];
    public GeometryMode GeometryMode { get; set; } = GeometryMode.EditableFloors;
    public string SectionName { get; set; } = "Urban Road";
    public List<string> GenerationNotes { get; set; } = [];
    public List<JunctionCut> JunctionCuts { get; set; } = [];
    [JsonIgnore] public string GenerationNotesSummary=>string.Join(" ",GenerationNotes);
    public DateTimeOffset? LastUpdated { get; set; }
    public bool NeedsUpdate { get; set; } = true;
    [JsonIgnore] public string Status => NeedsUpdate ? "Needs update" : PreservedComponentIds.Count>0 ? $"Generated ({PreservedComponentIds.Count} protected components)" : "Generated";
    [JsonIgnore] public double Length => Alignment.Length;
    [JsonIgnore] public double MinimumElevation => Profile.Points.Count > 0 ? SampleElevations().Min() : 0;
    [JsonIgnore] public double MaximumElevation => Profile.Points.Count > 0 ? SampleElevations().Max() : 0;
    [JsonIgnore] public double MaximumGradient => Profile.Points.Count > 1 ? Enumerable.Range(0, Profile.Points.Count - 1).Max(i => Math.Abs(Profile.Grade(i))) * 100 : 0;
    private IEnumerable<double> SampleElevations() => Profile.Points.Select(p => Profile.ElevationAt(p.Station)).Concat(
        Enumerable.Range(0, 201).Select(i => Profile.ElevationAt(Length * i / 200)));
    public void Validate()
    {
        if (SchemaVersion is not (1 or ParkingSchemaVersion)) throw new ArgumentException($"Unsupported road schema {SchemaVersion}; data was not changed.");
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("Road ID and name are required.");
        Metric.RequireFinite(StartingStation, Origin.X, Origin.Y, Origin.Z, Sampling.Interval, Sampling.CurveInterval, Sampling.ChordTolerance, Sampling.ChunkLength);
        if (Sampling.Interval < 0.1 || Sampling.CurveInterval < 0.1 || Sampling.ChordTolerance < 0.001 || Sampling.ChunkLength < 1)
            throw new ArgumentException("Sampling intervals ≥ 0.1 m, chord tolerance ≥ 0.001 m and chunk length ≥ 1 m are required.");
        Alignment.Validate(); Profile.Validate(Length); Section.Validate(); Site.Validate(this);
        foreach(var line in Markings)line.Validate(this);
        Corridor.ParkingZone.Validate(this);
        var cuts=JunctionCuts.OrderBy(c=>c.Start).ToList();
        for(int i=0;i<cuts.Count;i++){
            var c=cuts[i];Metric.RequireFinite(c.Start,c.End);
            if(c.JunctionId==Guid.Empty||c.Start<0||c.End>Length+1e-6||c.End-c.Start<0.01)
                throw new ArgumentException("Invalid intersection trim range.");
            if(i==0)continue;
            double gap=c.Start-cuts[i-1].End;
            if(gap< -1e-8||(gap>1e-8&&gap<.01-1e-8))
                throw new ArgumentException("Intersection cuts must share a boundary or leave room for a connecting road segment.");
        }
    }
}
public sealed class JunctionCut
{
    public Guid JunctionId { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public double? CenterStation { get; set; }
    public bool OpenLeftForParking { get; set; }
    public bool OpenRightForParking { get; set; }
}
// Numeric values remain compatible with previously saved project definitions.
public enum GeometryMode { DirectShape, EditableFloors }
public sealed class GeneratedComponent
{
    public string UniqueId { get; set; } = "";
    public Guid ComponentId { get; set; }
    public string Name { get; set; } = "";
    public string GeometrySignature { get; set; } = "";
    public bool IsFloor { get; set; }
    public bool MustRemainFloor { get; set; }
    public List<Guid> SourceComponentIds { get; set; } = [];
    public List<string> OwnedDependentUniqueIds { get; set; } = [];
}
public static class RoadJson
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new ArgumentException("Empty road data.");
    public static T Clone<T>(T value) => Read<T>(Write(value));
}
