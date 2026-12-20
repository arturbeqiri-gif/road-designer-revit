using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.Junctions;

public static partial class JunctionBuilder
{
    static List<V3> FitGutterToCurb(ComponentMesh gutter,List<(V3 Near,V3 Far,double Width,double Depth)> original,
        ComponentMesh curb,double rise,bool fromFirst)
    {
        double Parameter(V3 point){
            double best=double.PositiveInfinity,result=0;
            for(int i=1;i<original.Count;i++){
                var a=original[i-1].Far.XY;var v=original[i].Far.XY-a;
                double t=Math.Clamp((point.XY-a).Dot(v)/Math.Max(1e-20,v.Dot(v)),0,1);
                double distance=(point.XY-a-v*t).Length;
                if(distance<best){best=distance;result=i-1+t;}
            }
            return result;
        }
        var edge=new List<(double T,V3 Point)>();
        for(int i=0;i<curb.PatchTopVertexCount;i+=2){
            var point=curb.Vertices[i]-new V3(0,0,rise);
            edge.Add((Parameter(point),point));
        }
        if(!fromFirst)edge.Reverse();
        for(int i=1;i<edge.Count;i++)
            if(edge[i].T<=edge[i-1].T+1e-9)
                throw new ArgumentException("The curb folds across its gutter approach.");
        double start=edge[0].T,end=edge[^1].T;
        V3 At(double t,bool outer){
            int i=Math.Min(original.Count-2,(int)Math.Floor(t));
            i=Math.Max(0,i);
            var a=outer?original[i].Far:original[i].Near;
            var b=outer?original[i+1].Far:original[i+1].Near;
            return a+(b-a)*(t-i);
        }
        V3 Outer(double t){
            if(t<start){
                double weight=start<1e-9?0:t/start;
                weight=weight*weight*(3-2*weight);
                return At(t,true)+(edge[0].Point-At(start,true))*weight;
            }
            if(t>end){
                double total=original.Count-1-end;
                double weight=total<1e-9?0:(original.Count-1-t)/total;
                weight=weight*weight*(3-2*weight);
                return At(t,true)+(edge[^1].Point-At(end,true))*weight;
            }
            int i=edge.FindLastIndex(p=>p.T<=t);
            if(i==edge.Count-1)return edge[i].Point;
            return edge[i].Point+(edge[i+1].Point-edge[i].Point)*((t-edge[i].T)/(edge[i+1].T-edge[i].T));
        }
        var stations=Enumerable.Range(0,original.Count).Select(i=>(double)i)
            .Where(t=>!edge.Any(p=>Math.Abs(p.T-t)<1e-7)).Concat(edge.Select(p=>p.T)).Order().ToList();
        var outside=stations.Select(Outer).ToList();
        var samples=new List<(V3 Near,V3 Far,double Width,double Depth)>();
        for(int k=0;k<stations.Count;k++){
            double t=stations[k];
            int i=Math.Clamp((int)Math.Floor(t),0,original.Count-2);
            double blend=t-i;
            double width=original[i].Width+(original[i+1].Width-original[i].Width)*blend;
            double depth=original[i].Depth+(original[i+1].Depth-original[i].Depth)*blend;
            var far=outside[k];
            var before=k==0?outside[1].XY-far.XY:far.XY-outside[k-1].XY;
            var after=k==outside.Count-1?before:outside[k+1].XY-far.XY;
            var n1=before.Unit.Left;var n2=after.Unit.Left;var bisector=n1+n2;
            double denominator=bisector.Dot(n1);
            if(denominator<1e-8)throw new ArgumentException("The gutter turns back on itself.");
            var shift=bisector*(width/denominator);
            var near=far+new V3(shift.X,shift.Y,At(t,false).Z-At(t,true).Z);
            if(k==0||k==stations.Count-1)near=At(t,false);
            if(width<1e-7)far=near;
            samples.Add((near,far,width,depth));
        }
        gutter.Vertices.Clear();gutter.Faces.Clear();gutter.PatchBoundary.Clear();
        gutter.SurfaceArea=0;gutter.End=0;
        CloseStrip(gutter,samples);
        return samples.Select(p=>p.Near).ToList();
    }
}
