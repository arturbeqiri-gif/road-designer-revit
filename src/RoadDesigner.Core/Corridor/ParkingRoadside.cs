using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;

namespace RoadDesigner.Core.Corridor;

// Offsets follow the parking edge. At a taper corner the adjoining offset lines
// meet at a miter, and samples along each edge retain the perpendicular width.
internal sealed class ParkingRoadside(RoadDefinition road,bool left,double pavementWidth,IReadOnlyList<ParkingZone> zones)
{
    const double Step=.001;
    int Sign=>left?1:-1;

    internal bool Affects(double from,double to)=>zones.Any(z=>from<=z.End+z.Transition&&to>=z.Start-z.Transition);

    internal (V2 Edge,V2 Normal,double Rise) At(double station)
    {
        var edge=Edge(station);
        var zone=zones.FirstOrDefault(z=>z.Start<=station&&z.End>=station);
        double rise=zone==null?0:zone.WidthAt(station)*zone.SlopePercent/100;
        if(zone!=null){
            double[] breaks=[zone.Start,zone.Start+zone.Transition,zone.End-zone.Transition,zone.End];
            foreach(double corner in breaks)
                if(Math.Abs(station-corner)<1e-8)return (edge,Miter(corner),rise);
            int next=Array.FindIndex(breaks,d=>d>station);
            double from=breaks[next-1],to=breaks[next];
            double t=(station-from)/(to-from);
            var tangent=Tangent(station,station-from,to-station);
            double first=Miter(from).Dot(Tangent(from,0,Math.Min(Step,to-from)));
            double last=Miter(to).Dot(Tangent(to,Math.Min(Step,to-from),0));
            return (edge,tangent.Left*Sign+tangent*(first+(last-first)*t),rise);
        }

        var axis=road.Alignment.At(station).Tangent;
        double shift=0;
        foreach(var neighbor in zones.Where(z=>station>=z.Start-z.Transition&&station<=z.End+z.Transition))
        {
            bool before=station<neighbor.Start;
            double corner=before?neighbor.Start:neighbor.End;
            var tangent=before?Tangent(corner,Step,0):Tangent(corner,0,Step);
            double run=neighbor.Transition;
            foreach(var cut in road.JunctionCuts.Where(c=>!(left?c.OpenLeftForParking:c.OpenRightForParking))){
                if(before&&cut.End<=corner)run=Math.Min(run,corner-cut.End);
                if(!before&&cut.Start>=corner)run=Math.Min(run,cut.Start-corner);
            }
            if(run>1e-8)shift+=Miter(corner).Dot(tangent)*Math.Max(0,1-Math.Abs(corner-station)/run);
        }
        return (edge,axis.Left*Sign+axis*shift,rise);
    }

    V2 Edge(double station)
    {
        var zone=zones.FirstOrDefault(z=>z.Start<=station&&z.End>=station);
        return road.Alignment.Offset(station,Sign*(pavementWidth+(zone?.WidthAt(station)??0)));
    }

    V2 Tangent(double station,double before,double after)
    {
        double from=Math.Max(0,station-Math.Min(Step,before)),to=Math.Min(road.Length,station+Math.Min(Step,after));
        return to-from<1e-8?road.Alignment.At(station).Tangent:(Edge(to)-Edge(from)).Unit;
    }

    V2 Miter(double station)
    {
        var a=Tangent(station,Step,0).Left*Sign;
        var b=Tangent(station,0,Step).Left*Sign;
        if(station<1e-8)a=b;
        if(road.Length-station<1e-8)b=a;
        double denominator=1+a.Dot(b);
        if(denominator<1e-6)throw new ArgumentException("The parking taper folds the roadside edge.");
        return (a+b)*(1/denominator);
    }
}
