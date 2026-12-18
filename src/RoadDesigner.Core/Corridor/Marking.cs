using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.Core.Corridor;

public enum Pattern { Solid, Dashed, Double, Zebra }
public sealed class Marking
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Pattern Style {get;set;}
    public double Start {get;set;}
    public double End {get;set;}
    public double Offset {get;set;}
    public double Width {get;set;}=.12;
    public double Dash {get;set;}=3;
    public double Gap {get;set;}=3;
    public double Phase {get;set;}
    public string Material {get;set;}="Road Designer - White paint";

    public void Validate(RoadDefinition road)
    {
        Metric.RequireFinite(Start,End,Offset,Width,Dash,Gap,Phase);
        double extent=Style==Pattern.Double?Width+Gap/2:Width/2;
        double Lane(List<SectionComponent> side)=>side.TakeWhile(c=>c.Type==ComponentType.TrafficLane).Sum(c=>c.Width);
        if(Start<0||End>road.Length||End-Start<.05||Width<.02||Dash<.05||Gap<.02||
           Offset-extent < -Lane(road.Section.Right)-1e-8||Offset+extent>Lane(road.Section.Left)+1e-8||
           string.IsNullOrWhiteSpace(Material)||road.JunctionCuts.Any(c=>Start<c.End&&End>c.Start))
            throw new ArgumentException("Check marking dimensions and keep lines on asphalt outside junctions. Positive offset is left.");
    }

    public IEnumerable<ComponentMesh> Build(RoadDefinition road,List<double> stations)
    {
        double step=Dash+Gap;
        bool broken=Style is Pattern.Dashed or Pattern.Zebra;
        double first=broken?Start-((Phase%step+step)%step):Start;
        for(double pos=first;pos<End;pos+=step)
        {
            double from=Math.Max(Start,pos),to=broken?Math.Min(End,pos+Dash):End;
            if(to-from<.005)continue;
            if(Style==Pattern.Double)
            {
                yield return Strip(Offset-(Width+Gap)/2,from,to);
                yield return Strip(Offset+(Width+Gap)/2,from,to);
            }
            else yield return Strip(Offset,from,to);
            if(!broken)break;
        }
        ComponentMesh Strip(double center,double from,double to)
        {
            var m=new ComponentMesh{ComponentId=Id,SourceComponentIds=[Id],Component="Marking "+Style,
                Material=Material,Type=ComponentType.Marking,Thickness=.004,Start=from,End=to};
            var offsets=new SortedSet<double>{center-Width/2,center+Width/2};
            foreach(int sign in new[]{1,-1})
            {
                double edge=0;
                foreach(var c in sign>0?road.Section.Left:road.Section.Right)
                {
                    if(edge>center-Width/2+.001&&edge<center+Width/2-.001)offsets.Add(edge);
                    edge+=sign*c.Width;
                }
            }
            int n=offsets.Count;
            foreach(double d in stations.Where(v=>v>from+.001&&v<to-.001).Prepend(from).Append(to))
            foreach(double offset in offsets)
            {
                bool left=offset>0||offset==0&&center>0;
                double remaining=Math.Abs(offset);
                foreach(var c in left?road.Section.Left:road.Section.Right)
                {
                    if(remaining>c.Width+1e-8){remaining-=c.Width;continue;}
                    var (a,b)=Site.Heights(road,left,c,d);
                    var p=road.Alignment.Offset(d,offset);
                    m.Vertices.Add(new(p.X,p.Y,road.Profile.ElevationAt(d)+a+(b-a)*remaining/c.Width+.006));
                    break;
                }
            }
            int top=m.PatchTopVertexCount=m.Vertices.Count;
            m.Vertices.AddRange(m.Vertices.ToArray().Select(v=>v-new V3(0,0,m.Thickness)));
            for(int i=0;i<top-n;i++)if(i%n!=n-1)
            {
                m.Faces.AddRange([(i,i+n,i+1),(i+1,i+n,i+n+1),
                    (top+i,top+i+1,top+i+n),(top+i+1,top+i+n+1,top+i+n)]);
            }
            for(int i=0;i<top;i+=n)m.PatchBoundary.Add(i);
            for(int i=top-n+1;i<top;i++)m.PatchBoundary.Add(i);
            for(int i=top-n-1;i>=0;i-=n)m.PatchBoundary.Add(i);
            for(int i=n-2;i>0;i--)m.PatchBoundary.Add(i);
            for(int k=0;k<m.PatchBoundary.Count;k++)
            {
                int a=m.PatchBoundary[k],b=m.PatchBoundary[(k+1)%m.PatchBoundary.Count];
                m.Faces.AddRange([(a,b+top,b),(a,a+top,b+top)]);
            }
            m.SurfaceArea=m.Volume/m.Thickness;
            return m;
        }
    }
}
