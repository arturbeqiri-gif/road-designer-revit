using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.Junctions;

public static class JunctionFinder
{
    public static List<JunctionCandidate> Find(RoadDefinition a,RoadDefinition b,double endpointSnap=1)
    {
        if(a.Id==b.Id)throw new ArgumentException("Choose two different roads.");
        var hits=new List<JunctionCandidate>();
        double sa=0;
        foreach(var x in a.Alignment.Segments)
        {
            double sb=0;
            foreach(var y in b.Alignment.Segments)
            {
                var aa=World(x,a.Origin.XY);var bb=World(y,b.Origin.XY);
                foreach(var p in Intersections(aa,bb))if(Distance(aa,p) is { } da&&Distance(bb,p) is { } db)hits.Add(new(p,sa+da,sb+db));
                sb+=y.Length;
            }
            sa+=x.Length;
        }
        foreach(double s in new[]{0d,a.Length}){var p=a.Alignment.At(s).Point+a.Origin.XY;var projected=Project(b,p);if(projected.Distance<=endpointSnap)hits.Add(new(projected.Point,s,projected.Station));}
        foreach(double s in new[]{0d,b.Length}){var p=b.Alignment.At(s).Point+b.Origin.XY;var projected=Project(a,p);if(projected.Distance<=endpointSnap)hits.Add(new(projected.Point,projected.Station,s));}
        var result=new List<JunctionCandidate>();foreach(var hit in hits.OrderBy(h=>h.StationA))if(!result.Any(h=>Math.Abs(h.StationA-hit.StationA)<0.001&&Math.Abs(h.StationB-hit.StationB)<0.001))result.Add(hit);return result;
    }
    public static (V2 Point,double Station,double Distance) Project(RoadDefinition road,V2 world)
    {
        V2 point=default;double station=0,distance=double.PositiveInfinity,start=0;
        foreach(var original in road.Alignment.Segments)
        {
            var s=World(original,road.Origin.XY);var samples=new List<double>{0,s.Length};
            if(!s.IsArc)samples.Add(Math.Clamp((world-s.Start).Dot((s.End-s.Start).Unit),0,s.Length));
            else if((world-s.Center).Length>1e-9){var radial=s.Center+(world-s.Center).Unit*s.Radius;if(Distance(s,radial) is { } d)samples.Add(d);}
            foreach(var d in samples){var p=s.At(d).Point;double gap=(p-world).Length;if(gap<distance){point=p;station=start+d;distance=gap;}}
            start+=s.Length;
        }
        return(point,station,distance);
    }
    static AlignmentSegment World(AlignmentSegment s,V2 origin)=>new(){Start=s.Start+origin,End=s.End+origin,Center=s.Center+origin,Sweep=s.Sweep};
    static double? Distance(AlignmentSegment s,V2 p)
    {
        if(!s.IsArc){var v=s.End-s.Start;double t=(p-s.Start).Dot(v)/v.Dot(v);return t>=-1e-8&&t<=1+1e-8&&(s.Start+v*t-p).Length<1e-5?Math.Clamp(t,0,1)*s.Length:null;}
        if(Math.Abs((p-s.Center).Length-s.Radius)>1e-5)return null;
        double angle=Math.Atan2(p.Y-s.Center.Y,p.X-s.Center.X)-Math.Atan2(s.Start.Y-s.Center.Y,s.Start.X-s.Center.X);
        double directed=((angle*Math.Sign(s.Sweep))%(2*Math.PI)+2*Math.PI)%(2*Math.PI);
        if((p-s.Start).Length<1e-5)directed=0;
        return directed<=Math.Abs(s.Sweep)+1e-8?Math.Clamp(directed,0,Math.Abs(s.Sweep))*s.Radius:null;
    }
    static IEnumerable<V2> Intersections(AlignmentSegment a,AlignmentSegment b)
    {
        if(!a.IsArc&&!b.IsArc)
        {var u=a.End-a.Start;var v=b.End-b.Start;double det=u.Cross(v);if(Math.Abs(det)>1e-10)yield return a.Start+u*((b.Start-a.Start).Cross(v)/det);yield break;}
        if(a.IsArc&&!b.IsArc){foreach(var p in Intersections(b,a))yield return p;yield break;}
        if(!a.IsArc)
        {
            var u=a.End-a.Start;var q=a.Start-b.Center;double aa=u.Dot(u),bb=2*q.Dot(u),cc=q.Dot(q)-b.Radius*b.Radius,disc=bb*bb-4*aa*cc;
            if(disc>=0){yield return a.Start+u*((-bb-Math.Sqrt(disc))/(2*aa));if(disc>1e-10)yield return a.Start+u*((-bb+Math.Sqrt(disc))/(2*aa));}yield break;
        }
        var delta=b.Center-a.Center;double d=delta.Length;
        if(d<1e-9||d>a.Radius+b.Radius||d<Math.Abs(a.Radius-b.Radius))yield break;
        double x=(a.Radius*a.Radius-b.Radius*b.Radius+d*d)/(2*d),h=Math.Sqrt(Math.Max(0,a.Radius*a.Radius-x*x));var basePoint=a.Center+delta*(x/d);yield return basePoint+delta.Left*(h/d);if(h>1e-8)yield return basePoint-delta.Left*(h/d);
    }
}
