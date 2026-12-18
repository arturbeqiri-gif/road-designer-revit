using RoadDesigner.Core.Geometry;
namespace RoadDesigner.Core.Alignment;

public static class AlignmentDrawing
{
    // Fillet a picked polyline with tangent circular arcs of the requested radius.
    public static HorizontalAlignment FromPoints(IReadOnlyList<V2> points,double radius)
    {
        Metric.RequireFinite(radius);
        if(points.Count<2)throw new ArgumentException("Pick at least two different points.");
        if(radius<0)throw new ArgumentException("Curve radius cannot be negative.");
        var entry=points.ToArray();var exit=points.ToArray();var arcs=new AlignmentSegment?[points.Count];
        for(int i=1;i<points.Count-1;i++)
        {
            var u=(points[i]-points[i-1]).Unit;var v=(points[i+1]-points[i]).Unit;
            double turn=Math.Atan2(u.Cross(v),u.Dot(v));
            if(Math.Abs(turn)<1e-6)continue;
            if(radius<=0)throw new ArgumentException("A bent alignment requires a positive horizontal curve radius.");
            if(Math.Abs(turn)>Math.PI-0.01)throw new ArgumentException("Alignment reverses direction at a picked point.");
            double trim=radius*Math.Tan(Math.Abs(turn)/2);
            entry[i]=points[i]-u*trim;exit[i]=points[i]+v*trim;
            arcs[i]=new(){Start=entry[i],End=exit[i],Center=entry[i]+u.Left*(Math.Sign(turn)*radius),Sweep=turn};
        }
        var result=new HorizontalAlignment();
        for(int i=0;i<points.Count-1;i++)
        {
            var direction=(points[i+1]-points[i]).Unit;
            if((entry[i+1]-exit[i]).Dot(direction)<0.01)throw new ArgumentException("Curve radius is too large for the picked segment lengths. Reduce the radius or move the points farther apart.");
            result.Segments.Add(new(){Start=exit[i],End=entry[i+1]});
            if(arcs[i+1] is { } arc)result.Segments.Add(arc);
        }
        result.Validate();return result;
    }
    public static AlignmentSegment ArcThrough(V2 start,V2 through,V2 end)
    {
        var u=through-start;var v=end-start;double d=2*u.Cross(v);
        if(Math.Abs(d)<1e-9)throw new ArgumentException("Three arc points must not be collinear.");
        var offset=new V2((u.Dot(u)*v.Y-v.Dot(v)*u.Y)/d,(u.X*v.Dot(v)-v.X*u.Dot(u))/d);
        var center=start+offset;
        double a=Math.Atan2(start.Y-center.Y,start.X-center.X),b=Math.Atan2(through.Y-center.Y,through.X-center.X),c=Math.Atan2(end.Y-center.Y,end.X-center.X);
        double Positive(double angle)=>(angle%(2*Math.PI)+2*Math.PI)%(2*Math.PI);
        double sweep=Positive(c-a);if(Positive(b-a)>sweep)sweep-=2*Math.PI;
        return new(){Start=start,End=end,Center=center,Sweep=sweep};
    }
}
