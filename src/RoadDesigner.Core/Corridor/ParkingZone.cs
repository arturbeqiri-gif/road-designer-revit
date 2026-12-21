using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;

namespace RoadDesigner.Core.Corridor;

public enum ParkingLayout { Parallel, Perpendicular, Angled }

public sealed class ParkingZone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Left { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public ParkingLayout Layout { get; set; }
    public double Angle { get; set; } = 60;
    public bool ReverseAngle { get; set; }
    public double StallLength { get; set; } = 5.5;
    public double StallWidth { get; set; } = 2.5;
    public double Transition { get; set; } = 3;
    public double ManeuverWidth { get; set; }
    public double SlopePercent { get; set; } = -2;
    public bool MarkStalls { get; set; } = true;
    public int? RequestedStalls { get; set; }

    internal double Radians => (Layout==ParkingLayout.Perpendicular?90:Angle)*Math.PI/180;
    internal double StallDepth => Layout==ParkingLayout.Parallel?StallWidth:StallLength*Math.Sin(Radians);
    internal double Pitch => Layout==ParkingLayout.Parallel?StallLength:StallWidth/Math.Sin(Radians);
    internal double Skew => Layout==ParkingLayout.Angled?(ReverseAngle?-1:1)*StallLength*Math.Cos(Radians):0;
    internal double Depth => StallDepth+ManeuverWidth;
    internal double WidthAt(double station) =>
        Depth*Math.Clamp(Math.Min(station-Start,End-station)/Transition,0,1);

    internal static List<SectionComponent> Pavement(RoadDefinition road,bool left)=>
        (left?road.Section.Left:road.Section.Right).TakeWhile(c=>c.Type is ComponentType.TrafficLane or ComponentType.Shoulder).ToList();

    internal static void Validate(RoadDefinition road)
    {
        var ids=new HashSet<Guid>();
        foreach(var zone in road.ParkingZones)
        {
            Metric.RequireFinite(zone.Start,zone.End,zone.Angle,zone.StallLength,zone.StallWidth,
                zone.Transition,zone.ManeuverWidth,zone.SlopePercent);
            if(zone.Id==Guid.Empty||!ids.Add(zone.Id)||!Enum.IsDefined(zone.Layout))
                throw new ArgumentException("Invalid parking zone identity or layout.");
            if(zone.Start<0||zone.End>road.Length||zone.Transition<.25||zone.End-zone.Start<=2*zone.Transition||
                zone.StallLength<.5||zone.StallLength>30||zone.StallWidth<.5||zone.StallWidth>15||
                zone.ManeuverWidth<0||zone.ManeuverWidth>20||Math.Abs(zone.SlopePercent)>25||
                (zone.Layout==ParkingLayout.Angled&&(zone.Angle<15||zone.Angle>=90)))
                throw new ArgumentException("Check the parking range, stall dimensions, taper length, slope and angle.");
            if(!Pavement(road,zone.Left).Any(c=>c.Type==ComponentType.TrafficLane))
                throw new ArgumentException("Parking needs a traffic lane on the selected side.");
            if(zone.RequestedStalls is <1 or >5000)
                throw new ArgumentException("Enter a stall count from 1 to 5000.");
            if(road.JunctionCuts.Any(c=>zone.Start<=c.End+1e-8&&zone.End>=c.Start-1e-8&&
                !(zone.Left?c.OpenLeftForParking:c.OpenRightForParking)))
                throw new ArgumentException("Parking reaches the turning side of an intersection. Use the uninterrupted side or shorten the zone.");
            if(road.Controls.Any(c=>c.Left==zone.Left&&c.Driveway&&zone.Start<c.End&&zone.End>c.Start))
                throw new ArgumentException("Parking overlaps a driveway. Leave a gap between the parking zones.");
        }
        foreach(var side in road.ParkingZones.GroupBy(z=>z.Left))
        {
            double previous=0;
            foreach(var zone in side.OrderBy(z=>z.Start))
            {
                if(zone.Start<previous)throw new ArgumentException("Parking zones on the same side must have separate station ranges.");
                previous=zone.End;
            }
        }
    }
}
