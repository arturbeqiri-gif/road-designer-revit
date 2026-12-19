using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.Junctions;

public static partial class JunctionBuilder
{
    static bool SameLayout(Side a,Side b)=>a.Pavement.Concat(a.Bands).Select(c=>c.Type)
        .SequenceEqual(b.Pavement.Concat(b.Bands).Select(c=>c.Type));

    sealed class ButtJoint
    {
        internal record Rail(double Offset,double Distance,V2 End);
        readonly Arm a,b;
        public List<Rail> First {get;}
        public List<Rail> Second {get;}

        static V2 Edge(Arm arm,bool left,double d,double offset)
        {
            // An obtuse corner may intersect the tangent just beyond a branch endpoint.
            double station=arm.CenterStation+arm.Sign*d;
            double bounded=Math.Clamp(station,0,arm.Road.Length);
            var (p,t)=arm.Road.Alignment.At(bounded);
            double width=(left?arm.Left:arm.Right).Width+offset;
            return arm.Road.Origin.XY+p+t*(station-bounded)+t.Left*(arm.Sign*(left?width:-width));
        }

        (double A,double B,V2 P) Meet(double oa,double ob)
        {
            double x=0,y=0;
            for(int i=0;i<40;i++){
                var p=Edge(a,true,x,oa);var q=Edge(b,false,y,ob);var gap=q-p;
                if(gap.Length<1e-8)return(x,y,p);
                var u=(Edge(a,true,x+.001,oa)-Edge(a,true,x-.001,oa))*500;
                var v=(Edge(b,false,y+.001,ob)-Edge(b,false,y-.001,ob))*500;
                double cross=u.Cross(v);
                if(Math.Abs(cross)<1e-9)break;
                x+=Math.Clamp(gap.Cross(v)/cross,-25,25);
                y+=Math.Clamp(gap.Cross(u)/cross,-25,25);
            }
            throw new ArgumentException("The two section edges do not meet on these approaches.");
        }

        public ButtJoint(Arm a,Arm b)
        {
            this.a=a;this.b=b;
            var inner=Meet(0,0);
            var outer=Meet(a.Left.OutsideWidth,b.Right.OutsideWidth);
            int shared=Math.Min(a.Left.Bands.Count,b.Right.Bands.Count);
            bool sharedPrefix=a.Left.Bands.Take(shared).Select(c=>c.Type)
                .SequenceEqual(b.Right.Bands.Take(shared).Select(c=>c.Type));
            List<Rail> Rails(Arm arm,bool left,Side side){
                var rails=new List<Rail>{new(0,left?inner.A:inner.B,inner.P)};
                double offset=0;
                for(int i=0;i<side.Bands.Count;i++){
                    var band=side.Bands[i];
                    offset+=band.Width;
                    var other=left?b.Right:a.Left;
                    // With no opposite band the cap ends on the actual crossing road edge.
                    double opposite=sharedPrefix?other.Bands.Take(i+1).Sum(c=>c.Width):other.OutsideWidth*offset/side.OutsideWidth;
                    var hit=left?Meet(offset,opposite):Meet(opposite,offset);
                    double station=left?hit.A:hit.B;
                    if(!sharedPrefix){
                        // A shared straight meeting line also accommodates unmatched intermediate bands.
                        var seam=(outer.P-inner.P).Unit;
                        for(int iteration=0;iteration<20;iteration++){
                            var residual=(Edge(arm,left,station,offset)-inner.P).Cross(seam);
                            if(Math.Abs(residual)<1e-8)break;
                            var derivative=(Edge(arm,left,station+.001,offset)-Edge(arm,left,station-.001,offset)).Cross(seam)*500;
                            if(Math.Abs(derivative)<1e-9)throw new ArgumentException("Section edge is parallel to the joint.");
                            station-=residual/derivative;
                        }
                        if(Math.Abs((Edge(arm,left,station,offset)-inner.P).Cross(seam))>1e-6)
                            throw new ArgumentException("Could not intersect a section edge with the joint.");
                    }
                    rails.Add(new(offset,station,Edge(arm,left,station,offset)));
                }
                return rails;
            }
            First=Rails(a,true,a.Left);Second=Rails(b,false,b.Right);
        }

        public void Build(V2 center,Guid id,int index,Action<V3> append,List<ComponentMesh> meshes)
        {
            double cornerZ=(a.Height(First[0].Distance,true)+b.Height(Second[0].Distance,false))/2;
            void Approach(Arm arm,bool left,List<Rail> rails){
                var side=left?arm.Left:arm.Right;
                int n=Math.Max(2,(int)Math.Ceiling((arm.CutDistance-rails.Min(r=>r.Distance))/.35));
                V3 Vertex(Rail rail,double t,double rise){
                    double d=arm.CutDistance+(rail.Distance-arm.CutDistance)*t;
                    var xy=Edge(arm,left,d,rail.Offset);
                    double z=arm.Height(d,left)+t*(cornerZ-arm.Height(rails[0].Distance,left));
                    return new(xy.X,xy.Y,z+rise);
                }
                for(int i=0;i<=n;i++)append(Vertex(rails[0],left?(double)i/n:1-(double)i/n,0));
                double rise=0;
                for(int bandIndex=0;bandIndex<side.Bands.Count;bandIndex++){
                    var band=side.Bands[bandIndex];rise+=band.ElevationOffset;
                    var mesh=new ComponentMesh{ComponentId=Id(id,$"butt/{index}/{left}/{band.Id}"),
                        Component=band.Type+" end "+(index+1),Type=band.Type,Material=band.Material,Thickness=band.Thickness};
                    var samples=new List<(V3,V3,double,double)>();
                    double farRise=rise+band.Width*band.SlopePercent/100;
                    var origin=new V3(center.X,center.Y,0);
                    for(int i=0;i<=n;i++){
                        double t=(double)i/n;
                        samples.Add((Vertex(rails[bandIndex],t,rise)-origin,Vertex(rails[bandIndex+1],t,farRise)-origin,band.Width,band.Thickness));
                    }
                    CloseStrip(mesh,samples);meshes.Add(mesh);rise=farRise;
                }
            }
            Approach(a,true,First);Approach(b,false,Second);
        }
    }
}
