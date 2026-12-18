using RoadDesigner.Core.Alignment;
namespace RoadDesigner.Core.Geometry;

public static class PolygonTriangulator
{
    public static List<(int A,int B,int C)> Triangulate(IReadOnlyList<V2> polygon)
    {
        if(polygon.Count<3)throw new ArgumentException("Intersection outline has fewer than three vertices.");
        for(int i=0;i<polygon.Count;i++)for(int j=i+2;j<polygon.Count;j++)
            if(!(i==0&&j==polygon.Count-1)&&HorizontalAlignment.Intersects(polygon[i],polygon[(i+1)%polygon.Count],polygon[j],polygon[(j+1)%polygon.Count]))throw new ArgumentException("Intersection boundary intersects itself. Reduce return radius or shorten the approaches.");
        double area=Enumerable.Range(0,polygon.Count).Sum(i=>polygon[i].Cross(polygon[(i+1)%polygon.Count]));
        if(area<=1e-8)throw new ArgumentException("Intersection boundary has reversed or zero area.");
        var remaining=Enumerable.Range(0,polygon.Count).ToList();var triangles=new List<(int,int,int)>();
        while(remaining.Count>3)
        {
            int ear=-1;double best=-1;
            for(int k=0;k<remaining.Count;k++)
            {
                int a=remaining[(k+remaining.Count-1)%remaining.Count],b=remaining[k],c=remaining[(k+1)%remaining.Count];var pa=polygon[a];var pb=polygon[b];var pc=polygon[c];double cross=(pb-pa).Cross(pc-pa);
                if(cross<=1e-9)continue;
                if(remaining.Any(p=>p!=a&&p!=b&&p!=c&&Inside(polygon[p],pa,pb,pc,1e-10)))continue;
                double quality=cross/((pb-pa).Dot(pb-pa)+(pc-pb).Dot(pc-pb)+(pa-pc).Dot(pa-pc));if(quality>best){best=quality;ear=k;}
            }
            if(ear<0)throw new ArgumentException("Cannot triangulate the intersection outline without folded or degenerate faces.");
            int prev=remaining[(ear+remaining.Count-1)%remaining.Count],point=remaining[ear],next=remaining[(ear+1)%remaining.Count];triangles.Add((prev,point,next));remaining.RemoveAt(ear);
        }
        if((polygon[remaining[1]]-polygon[remaining[0]]).Cross(polygon[remaining[2]]-polygon[remaining[0]])<=1e-9)throw new ArgumentException("Degenerate final intersection triangle.");triangles.Add((remaining[0],remaining[1],remaining[2]));return triangles;
    }
    public static bool Inside(V2 p,V2 a,V2 b,V2 c,double tolerance=1e-9)=>(b-a).Cross(p-a)>=-tolerance&&(c-b).Cross(p-b)>=-tolerance&&(a-c).Cross(p-c)>=-tolerance;
}
