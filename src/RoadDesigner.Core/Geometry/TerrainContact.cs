namespace RoadDesigner.Core.Geometry;

// Clip each underside facet against actual ground triangles, including holes and partial coverage.
public sealed class TerrainContact
{
    public bool NeedsCut {get;private set;}
    public List<List<(V3 Bottom,V3 Top)>> Fill {get;}=[];

    static List<V2> Clip(List<V2> points,Func<V2,double> side)
    {
        var result=new List<V2>();
        if(points.Count==0)return result;
        var a=points[^1];double da=side(a);
        foreach(var b in points)
        {
            double db=side(b);
            if((da<0)!=(db<0))result.Add(a+(b-a)*(da/(da-db)));
            if(db>=0)result.Add(b);
            a=b;da=db;
        }
        return result;
    }

    public void Add(TerrainTriangle underside,IReadOnlyList<TerrainTriangle> ground)
    {
        var (a,b,c)=underside;
        var normal=(b-a).Cross(c-a);
        if(Math.Abs(normal.Z)<1e-10)return;
        double Z(V2 p)=>a.Z-((p.X-a.X)*normal.X+(p.Y-a.Y)*normal.Y)/normal.Z;
        double minX=Math.Min(a.X,Math.Min(b.X,c.X)),maxX=Math.Max(a.X,Math.Max(b.X,c.X));
        double minY=Math.Min(a.Y,Math.Min(b.Y,c.Y)),maxY=Math.Max(a.Y,Math.Max(b.Y,c.Y));
        foreach(var (u,v,w) in ground)
        {
            if(u.X<minX&&v.X<minX&&w.X<minX||u.X>maxX&&v.X>maxX&&w.X>maxX||
               u.Y<minY&&v.Y<minY&&w.Y<minY||u.Y>maxY&&v.Y>maxY&&w.Y>maxY)continue;
            var n=(v-u).Cross(w-u);
            if(Math.Abs(n.Z)<1e-10)continue;
            double Ground(V2 p)=>u.Z-((p.X-u.X)*n.X+(p.Y-u.Y)*n.Y)/n.Z;
            double Height(V2 p)=>Z(p)-Ground(p);
            List<V2> poly=normal.Z>0?[a.XY,b.XY,c.XY]:[a.XY,c.XY,b.XY];
            foreach(var (start,end) in new[]{(u,v),(v,w),(w,u)})
                poly=Clip(poly,p=>Math.Sign(n.Z)*(end.XY-start.XY).Cross(p-start.XY));
            if(poly.Count<3||Area(poly)<1e-9)continue;
            NeedsCut|=poly.Any(p=>Height(p)<-1e-5);
            if(!poly.Any(p=>Height(p)>.0001))continue;
            poly=Clip(poly,Height);
            for(int i=poly.Count-1;i>=0&&poly.Count>=3;i--)
                if((poly[i]-poly[(i+1)%poly.Count]).Length<.00001)poly.RemoveAt(i);
            if(poly.Count>=3&&Area(poly)>1e-8)
                Fill.Add(poly.Select(p=>(new V3(p.X,p.Y,Ground(p)),new V3(p.X,p.Y,Z(p)))).ToList());
        }
    }
    static double Area(List<V2> p)=>Enumerable.Range(1,p.Count-2)
        .Sum(i=>(p[i]-p[0]).Cross(p[i+1]-p[0]))/2;
}
