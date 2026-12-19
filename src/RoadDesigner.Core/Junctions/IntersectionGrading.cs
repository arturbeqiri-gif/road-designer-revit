using RoadDesigner.Core.Geometry;
namespace RoadDesigner.Core.Junctions;

public static partial class JunctionBuilder
{
    // Flip internal diagonals only. Boundary vertices and elevations remain constrained
    // to the approaches; the score discourages steep, narrow interior triangles.
    static void ImproveGrading(List<(int A,int B,int C)> triangles,IReadOnlyList<V3> points)
    {
        double Grade((int A,int B,int C) f){
            var n=(points[f.B]-points[f.A]).Cross(points[f.C]-points[f.A]);
            return (n.X*n.X+n.Y*n.Y)/(n.Z*n.Z);
        }
        bool Positive(int a,int b,int c)=>(points[b].XY-points[a].XY).Cross(points[c].XY-points[a].XY)>1e-9;
        for(int pass=0;pass<triangles.Count*10;pass++){
            bool changed=false;
            var edges=new Dictionary<(int,int),(int Face,int Opposite)>();
            for(int i=0;i<triangles.Count;i++){
                var f=triangles[i];
                foreach(var (a,b,c) in new[]{(f.A,f.B,f.C),(f.B,f.C,f.A),(f.C,f.A,f.B)}){
                    if(!edges.TryGetValue((b,a),out var other)){edges[(a,b)]=(i,c);continue;}
                    int d=other.Opposite;
                    if(!Positive(c,d,b)||!Positive(d,c,a))continue;
                    var first=(A:c,B:d,C:b);var second=(A:d,B:c,C:a);
                    double oldMax=Math.Max(Grade(f),Grade(triangles[other.Face]));
                    double newMax=Math.Max(Grade(first),Grade(second));
                    if(!double.IsFinite(newMax)||newMax>=oldMax-1e-10)continue;
                    triangles[i]=first;triangles[other.Face]=second;changed=true;break;
                }
                if(changed)break;
            }
            if(!changed)break;
        }
    }
}
