using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.Junctions;

public static partial class JunctionBuilder
{
    static double SmoothGrade(double t,double length,double a,double b,double ga,double gb)
        =>(2*t*t*t-3*t*t+1)*a+(t*t*t-2*t*t+t)*length*ga+
          (-2*t*t*t+3*t*t)*b+(t*t*t-t*t)*length*gb;

    // Each rail meets the approach at its saved elevation and longitudinal grade.
    static double GradeRail(List<EdgePoint> path,int index,Arm a,Arm b,
        Func<double,double> first,Func<double,double> last)
    {
        if(a.Road.Id==b.Road.Id && a.Sign!=b.Sign)
            return first(JunctionFinder.Project(a.Road,path[index].Point).Station);
        double length=0,distance=0;
        for(int i=1;i<path.Count;i++){
            double delta=(path[i].Point-path[i-1].Point).Length;
            length+=delta;if(i<=index)distance+=delta;
        }
        double step=.01;
        double s=a.CutStation,r=b.CutStation;
        double sa=Math.Max(0,s-step),sb=Math.Min(a.Road.Length,s+step);
        double ra=Math.Max(0,r-step),rb=Math.Min(b.Road.Length,r+step);
        double ga=-(first(sb)-first(sa))/(sb-sa)*a.Sign;
        double gb=(last(rb)-last(ra))/(rb-ra)*b.Sign;
        return SmoothGrade(distance/length,length,first(s),last(r),ga,gb);
    }

    // A missing outer band ends on the rounded return. Its outside rail follows
    // the original road offset, and the cap retains every sampled return vertex.
    static List<V3> RoundedBandEnd(ComponentMesh mesh,Arm owner,bool left,SectionComponent component,
        double innerOffset,List<V3> cut,V2 center,bool curbAlongBoundary=false,bool followCurbBack=false)
    {
        double Offset(V3 p){
            var hit=JunctionFinder.Project(owner.Road,p.XY);
            var tangent=owner.Road.Alignment.At(hit.Station).Tangent*owner.Sign;
            return (p.XY-hit.Point).Dot(tangent.Left)*(left?1:-1)-(left?owner.Left:owner.Right).Width;
        }
        V3 Crossing(V3 a,V3 b,double target){
            double lo=0,hi=1;
            for(int i=0;i<45;i++){
                double t=(lo+hi)/2;var p=a+(b-a)*t;
                if(Offset(p)<target)lo=t;else hi=t;
            }
            return a+(b-a)*((lo+hi)/2);
        }
        var boundary=new List<V3>();
        // A continuous curb already defines the inside edge from the approach seam.
        if(followCurbBack)boundary.Add(cut[0]);
        bool started=followCurbBack,ended=false;
        for(int i=1;i<cut.Count;i++){
            var a=cut[i-1];var b=cut[i];double x=Offset(a),y=Offset(b);
            if(!started && y>innerOffset+1e-8){
                if(x>innerOffset+1e-6)throw new ArgumentException("Return does not reach the band inner edge.");
                boundary.Add(Crossing(a,b,innerOffset));started=true;
            }
            if(!started)continue;
            if(y>=innerOffset+component.Width){
                boundary.Add(Crossing(a,b,innerOffset+component.Width));ended=true;break;
            }
            boundary.Add(b);
        }
        if(!ended)throw new ArgumentException("The rounded return does not reach the outside band edge. Extend the approach or increase its radius.");
        double start=owner.CutStation;
        double near=JunctionFinder.Project(owner.Road,boundary[0].XY).Station;
        double far=JunctionFinder.Project(owner.Road,boundary[^1].XY).Station;
        var side=left?owner.Left:owner.Right;
        var baseComponent=curbAlongBoundary?
            side.Bands.TakeWhile(c=>c.Type is not (ComponentType.Curb or ComponentType.Sidewalk)).LastOrDefault()??side.Pavement[^1]:
            side.Pavement[^1];
        double Pavement(double station)=>owner.Road.Profile.ElevationAt(station)+
            Site.Heights(owner.Road,owner.Sign>0?left:!left,baseComponent,station).outer;
        double innerRise=Site.Heights(owner.Road,owner.Sign>0?left:!left,component,start).inner-
            Site.Heights(owner.Road,owner.Sign>0?left:!left,baseComponent,start).outer;
        double outerRise=innerRise+component.Width*component.SlopePercent/100;
        double capOuterRise=curbAlongBoundary?innerRise:outerRise;
        V3 OnRail(double station,double offset,double rise,double endStation,double endZ){
            var xy=owner.Road.Alignment.Offset(station,owner.Sign*(left?1:-1)*((left?owner.Left:owner.Right).Width+offset))+owner.Road.Origin.XY;
            double total=Math.Abs(endStation-start);
            double t=total<1e-8?1:Math.Abs(station-start)/total;
            // Start correction early with zero rate at the approach seam.
            double z=Pavement(station)+rise+(endZ-Pavement(endStation)-rise)*t*t*(3-2*t);
            return new(xy.X,xy.Y,z);
        }
        var polygon=new List<V3>();
        void Rail(double end,double offset,double rise,double endZ,bool reverse){
            int count=Math.Max(2,(int)Math.Ceiling(Math.Abs(end-start)/.35));
            for(int i=0;i<=count;i++){
                int k=reverse?count-i:i;
                double station=start+(end-start)*k/count;
                var p=OnRail(station,offset,rise,end,endZ);
                if(polygon.Count==0||(p-polygon[^1]).Length>1e-7)polygon.Add(p);
            }
        }
        double endZ=boundary[^1].Z+capOuterRise;
        if(followCurbBack){
            polygon.AddRange(boundary.Select(p=>p+new V3(0,0,component.ElevationOffset)));
            endZ=polygon[^1].Z;
        }else{
            Rail(near,innerOffset,innerRise,boundary[0].Z+innerRise,false);
            foreach(var p in boundary.Skip(1)){
                double t=Math.Clamp((Offset(p)-innerOffset)/component.Width,0,1);
                polygon.Add(p+new V3(0,0,innerRise+t*(capOuterRise-innerRise)));
            }
        }
        var curbContact=polygon.ToList();
        Rail(far,innerOffset+component.Width,outerRise,endZ,true);
        if((polygon[0]-polygon[^1]).Length<1e-7)polygon.RemoveAt(polygon.Count-1);
        double area=Enumerable.Range(0,polygon.Count).Sum(i=>polygon[i].XY.Cross(polygon[(i+1)%polygon.Count].XY));
        if(area<0)polygon.Reverse();
        int n=polygon.Count;
        mesh.PatchTopVertexCount=n;mesh.PatchBoundary=Enumerable.Range(0,n).ToList();
        mesh.Vertices.AddRange(polygon.Select(p=>p-new V3(center.X,center.Y,0)));
        mesh.Vertices.AddRange(mesh.Vertices.ToArray().Select(p=>p-new V3(0,0,component.Thickness)));
        foreach(var f in PolygonTriangulator.Triangulate(polygon.Select(p=>p.XY).ToList())){
            mesh.Faces.Add(f);mesh.Faces.Add((n+f.A,n+f.C,n+f.B));
            mesh.SurfaceArea+=(polygon[f.B]-polygon[f.A]).Cross(polygon[f.C]-polygon[f.A]).Length/2;
        }
        for(int i=0;i<n;i++){int k=(i+1)%n;mesh.Faces.Add((i,n+i,n+k));mesh.Faces.Add((i,n+k,k));}
        Orient(mesh);
        return curbContact;
    }

    // The sidewalk boundary is the back of the curb. Offset its consecutive
    // segments by the fixed section width, using miters at sampled arc vertices.
    static void CurbAlongSidewalk(ComponentMesh mesh,SectionComponent curb,Arm owner,bool left,List<V3> contact,V2 center)
    {
        var samples=new List<(V3 Near,V3 Far,double Width,double Depth)>();
        var origin=new V3(center.X,center.Y,0);
        for(int i=0;i<contact.Count;i++){
            var before=i==0?contact[1].XY-contact[0].XY:contact[i].XY-contact[i-1].XY;
            var after=i==contact.Count-1?before:contact[i+1].XY-contact[i].XY;
            var n1=before.Unit.Left*(left?1:-1);var n2=after.Unit.Left*(left?1:-1);
            var bisector=n1+n2;
            double denominator=bisector.Dot(n1);
            if(denominator<1e-8)throw new ArgumentException("The sidewalk curb turns back on itself.");
            var shift=bisector*(curb.Width/denominator);
            if(i==0)shift=owner.Road.Alignment.At(owner.CutStation).Tangent.Left*
                (-owner.Sign*(left?1:-1)*curb.Width);
            var back=contact[i];
            var front=back+new V3(shift.X,shift.Y,-curb.Width*curb.SlopePercent/100);
            samples.Add((front-origin,back-origin,curb.Width,curb.Thickness));
        }
        CloseStrip(mesh,samples);
    }
}
