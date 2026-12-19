using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.CrossSection;

public sealed class LocalSection
{
    public double Station { get;set; }
    public bool Left { get;set; }
    public double Slope { get;set; } = -2;
    public double Before { get;set; } = 20;
    public double After { get;set; } = 20;
    public bool Smooth { get;set; } = true;
    public bool Driveway { get;set; }
    public double Width { get;set; } = 4;
    public double Rise { get;set; } = .02;
    public double Half => Driveway ? Width/2 : 0;
    public double Start => Station-Half-Before;
    public double End => Station+Half+After;
    public double Weight(double d)
    {
        double t=Math.Clamp(Math.Min((d-Start)/Before,(End-d)/After),0,1);
        return Smooth?t*t*(3-2*t):t;
    }
}

public static class Site
{
    public static void Insert(List<SectionComponent> side,bool gutter,bool outside=false)
    {
        int curb=side.FindIndex(c=>c.Type==ComponentType.Curb);
        int walk=side.FindIndex(c=>c.Type==ComponentType.Sidewalk);
        int index=gutter?curb:outside?walk+1:curb+1;
        if(curb<0||outside&&walk<curb)throw new ArgumentException("Add a curb and, for an outer strip, a sidewalk first.");
        var type=gutter?ComponentType.Gutter:ComponentType.GreenStrip;
        if(side.ElementAtOrDefault(gutter?index-1:index)?.Type==type)throw new ArgumentException("Already present at this position.");
        side.Insert(index,new(){Type=type,Width=.5,Thickness=gutter?.15:.2,SlopePercent=gutter?-5:-2,Material=gutter?"Road Designer - Concrete gutter":"Road Designer - Grass"});
    }

    // Lane overrides retain their original meaning. On a path, adjust its walking surface instead.
    public static ComponentType? SlopeSurface(IReadOnlyList<SectionComponent> side)
    {
        if(side.Count==0)return null;
        foreach(var type in new[]{ComponentType.TrafficLane,ComponentType.Sidewalk,ComponentType.Shoulder})
            if(side.Any(c=>c.Type==type))return type;
        return side[0].Type;
    }
    public static void Validate(RoadDefinition r)
    {
        if(!double.IsFinite(r.Spacing)||r.Spacing<.1||r.Length/r.Spacing>10000)throw new ArgumentException("Use spacing >= 0.1 m and at most 10000 sections.");
        foreach(var p in r.Controls)
        {
            Geometry.Metric.RequireFinite(p.Station,p.Before,p.After,p.Width,p.Rise,p.Slope);
            var side=p.Left?r.Section.Left:r.Section.Right;
            if(p.Station<0||p.Station>r.Length||Math.Min(p.Before,p.After)<.05||Math.Abs(p.Slope)>25||
               !side.Any(c=>c.Type==(p.Driveway?ComponentType.Curb:SlopeSurface(side))))
                throw new ArgumentException("Check station, slope, transitions and required lane or curb.");
            if(p.Driveway&&(p.Start<0||p.End>r.Length||p.Width<.1||p.Rise<0||p.Rise>side.First(c=>c.Type==ComponentType.Curb).ElevationOffset))
                throw new ArgumentException("Driveway must fit the road and existing curb height.");
            if(p.Driveway&&r.JunctionCuts.Any(c=>p.Start<c.End&&p.End>c.Start))
                throw new ArgumentException($"Station {p.Station:F2} m is inside an intersection. Move the driveway outside the junction.");
            if(r.Controls.Any(q=>q!=p&&q.Left==p.Left&&q.Driveway==p.Driveway&&(p.Driveway?q.Start<p.End&&q.End>p.Start:Math.Abs(q.Station-p.Station)<.01)))
                throw new ArgumentException("Duplicate station or overlapping driveway.");
        }
    }

    public static (double inner,double outer) Heights(RoadDefinition r,bool left,SectionComponent target,double d)
    {
        LocalSection? a=null,b=null,drive=null;
        foreach(var p in r.Controls)
        {
            if(p.Left!=left)continue;
            if(p.Driveway){if(d>=p.Start&&d<=p.End)drive=p;continue;}
            if(p.Station<=d&&(a==null||a.Station<p.Station))a=p;
            if(p.Station>d&&(b==null||b.Station>p.Station))b=p;
        }
        double x=a?.Weight(d)??0,y=b?.Weight(d)??0;
        if(a!=null&&b!=null)
        {
            double t=(d-a.Station)/(b.Station-a.Station);
            if(a.End>b.Station)x*=1-t;
            if(b.Start<a.Station)y*=t;
        }
        double h=0;
        foreach(var c in left?r.Section.Left:r.Section.Right)
        {
            double slope=c.SlopePercent;
            if((a!=null||b!=null)&&c.Type==SlopeSurface(left?r.Section.Left:r.Section.Right))
                slope+=(x*((a?.Slope??slope)-slope)+y*((b?.Slope??slope)-slope))/Math.Max(1,x+y);
            h+=c.ElevationOffset;
            if(c.Type==ComponentType.Curb&&drive!=null)h+=drive.Weight(d)*(drive.Rise-c.ElevationOffset);
            double outer=h+c.Width*slope/100;
            if(c==target)return(h,outer);
            h=outer;
        }
        throw new ArgumentException("Missing component.");
    }
}
