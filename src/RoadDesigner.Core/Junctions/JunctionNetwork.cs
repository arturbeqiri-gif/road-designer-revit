using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.Junctions;

public sealed class JunctionNetworkPlan
{
    public required List<RoadDefinition> Roads { get; init; }
    public required List<JunctionPlan> Junctions { get; init; }
}
public static class JunctionNetwork
{
    public static JunctionDefinition AttachBranch(JunctionDefinition candidate,IEnumerable<JunctionDefinition> saved)
    {
        var definitions=saved.ToList();
        if(candidate.AdditionalRoadIds.Count!=0||definitions.Any(j=>j.Id==candidate.Id))return candidate;
        var existing=definitions.FirstOrDefault(j=>(j.Center-candidate.Center).Length<=.05&&
            j.ContainsRoad(candidate.RoadAId)!=j.ContainsRoad(candidate.RoadBId));
        if(existing==null)return candidate;
        var combined=RoadJson.Clone(existing);
        combined.Version=JunctionDefinition.MultiRoadVersion;
        combined.AdditionalRoadIds.Add(existing.ContainsRoad(candidate.RoadAId)?candidate.RoadBId:candidate.RoadAId);
        return combined;
    }

    public static JunctionNetworkPlan Build(IEnumerable<RoadDefinition> sourceRoads,IEnumerable<JunctionDefinition> sourceJunctions,IEnumerable<Guid> seedRoadIds)
    {
        var roads=sourceRoads.ToDictionary(r=>r.Id,r=>RoadJson.Clone(r));var junctions=sourceJunctions.Select(RoadJson.Clone).ToList();var ids=seedRoadIds.ToHashSet();
        int count;
        do{
            count=ids.Count;
            foreach(var j in junctions)if(j.ConnectedRoadIds().Any(ids.Contains))ids.UnionWith(j.ConnectedRoadIds());
        }while(count!=ids.Count);
        if(ids.Any(id=>!roads.ContainsKey(id)))throw new ArgumentException("A connected road definition is missing. Restore that road or remove the invalid intersection first.");
        var connected=junctions.Where(j=>j.ConnectedRoadIds().Any(ids.Contains)).ToList();var selected=ids.Select(id=>roads[id]).ToList();
        var known=junctions.Select(j=>j.Id).ToHashSet();
        foreach(var road in selected){if(road.JunctionCuts.Any(c=>!known.Contains(c.JunctionId)))throw new ArgumentException("A saved intersection definition is missing. Restore it before regenerating the network.");road.JunctionCuts=[];}
        // Endpoint matching can affect a second junction on the same road. Re-evaluate on the final profiles.
        bool stable=false;
        for(int iteration=0;iteration<10;iteration++)
        {
            var before=selected.SelectMany(r=>r.Profile.Points.Select(p=>(p.Station,p.Elevation))).ToArray();
            foreach(var j in connected)JunctionBuilder.Build(j,roads);
            var after=selected.SelectMany(r=>r.Profile.Points.Select(p=>(p.Station,p.Elevation))).ToArray();
            if(before.Length==after.Length&&before.Zip(after,(a,b)=>a.Station==b.Station&&Math.Abs(a.Elevation-b.Elevation)<1e-7).All(same=>same)){stable=true;break;}
        }
        if(!stable)throw new ArgumentException("Automatic branch elevations do not converge in this network. Disable endpoint matching and set the profiles explicitly.");
        var plans=connected.Select(j=>JunctionBuilder.Build(j,roads)).ToList();
        var constraints=FitAdjacentApproaches(plans,selected);
        for(int i=0;i<plans.Count;i++)
            if(constraints.TryGetValue(plans[i].Definition.Id,out var limits))
                plans[i]=JunctionBuilder.Build(plans[i].Definition,roads,limits);
        foreach(var plan in plans)foreach(var cut in plan.Cuts)roads[cut.Key].JunctionCuts.Add(cut.Value);
        var byId=plans.ToDictionary(p=>p.Definition.Id);
        foreach(var road in selected){
            road.Validate();CorridorBuilder.Build(road);
            var ordered=road.JunctionCuts.OrderBy(c=>c.Start).ToList();
            for(int i=1;i<ordered.Count;i++){
                var before=ordered[i-1];var after=ordered[i];
                if(Math.Abs(after.Start-before.End)>1e-8)continue;
                string note=$"Adjacent intersections share a cross section on '{road.Name}' at {Metric.Station(road.StartingStation+after.Start)}.";
                byId[before.JunctionId].Definition.DesignNotes.Add(note);
                byId[after.JunctionId].Definition.DesignNotes.Add(note);
            }
        }
        var footprints=plans.Select(Footprint).ToList();
        for(int i=0;i<plans.Count;i++)for(int k=i+1;k<plans.Count;k++)
        {
            var a=footprints[i];var b=footprints[k];
            if(a.Bounds.Intersects(b.Bounds)&&a.Triangles.Any(x=>b.Triangles.Any(y=>x.Overlaps(y))))
                throw new ArgumentException($"'{plans[i].Definition.Name}' and '{plans[k].Definition.Name}' have overlapping pavement or roadside components in plan. Reduce the curb radius or revise the connection layout.");
        }
        return new(){Roads=selected,Junctions=plans};
    }

    static Dictionary<Guid,Dictionary<Guid,(double Start,double End)>> FitAdjacentApproaches(
        IReadOnlyList<JunctionPlan> plans,IReadOnlyList<RoadDefinition> roads)
    {
        const double preferredGap=.10;
        const double minimumGap=.01;
        var limits=new Dictionary<Guid,Dictionary<Guid,(double Start,double End)>>();
        foreach(var road in roads)
        {
            var along=plans.Where(p=>p.Cuts.ContainsKey(road.Id)).OrderBy(p=>p.MinimumCuts[road.Id].Station).ToList();
            for(int i=1;i<along.Count;i++)
            {
                var left=along[i-1];var right=along[i];
                double leftEnd=left.Cuts[road.Id].End,rightStart=right.Cuts[road.Id].Start;
                double currentGap=rightStart-leftEnd;
                if(currentGap>=minimumGap||Math.Abs(currentGap)<=1e-8)continue;

                double minimumEnd=left.MinimumCuts[road.Id].End,maximumStart=right.MinimumCuts[road.Id].Start;
                double free=maximumStart-minimumEnd;
                if(free< -1e-8 || (currentGap>0&&free<minimumGap))
                    throw new ArgumentException($"'{left.Definition.Name}' and '{right.Definition.Name}' cannot fit on '{road.Name}' with the current curb radii and approach settings. Reduce a curb radius or enable automatic approach fitting.");

                // When a useful connector length cannot fit, both patches use the same cross section.
                double halfGap=free>=preferredGap?preferredGap/2:0;
                if(currentGap>0&&halfGap==0)halfGap=minimumGap/2;
                double lower=Math.Max(minimumEnd+halfGap,rightStart-halfGap);
                double upper=Math.Min(maximumStart-halfGap,leftEnd+halfGap);
                double seam=Math.Clamp((leftEnd+rightStart)/2,lower,Math.Max(lower,upper));
                if(leftEnd-(seam-halfGap)>1e-8)Save(left,road.Id,null,seam-halfGap);
                if(seam+halfGap-rightStart>1e-8)Save(right,road.Id,seam+halfGap,null);
            }
        }
        return limits;

        void Save(JunctionPlan plan,Guid road,double? start,double? end)
        {
            if(!limits.TryGetValue(plan.Definition.Id,out var byRoad))limits[plan.Definition.Id]=byRoad=[];
            var bounds=byRoad.GetValueOrDefault(road,(Start:double.NegativeInfinity,End:double.PositiveInfinity));
            byRoad[road]=(start??bounds.Start,end??bounds.End);
        }
    }

    readonly record struct Bounds(double Left,double Bottom,double Right,double Top)
    {
        public bool Intersects(Bounds other)=>Left<other.Right-1e-8&&other.Left<Right-1e-8&&
            Bottom<other.Top-1e-8&&other.Bottom<Top-1e-8;
    }

    readonly record struct Triangle(V2 A,V2 B,V2 C,Bounds Bounds)
    {
        public bool Overlaps(Triangle other)=>Bounds.Intersects(other.Bounds)&&
            HasInterior(other,A,B)&&HasInterior(other,B,C)&&HasInterior(other,C,A)&&
            HasInterior(this,other.A,other.B)&&HasInterior(this,other.B,other.C)&&HasInterior(this,other.C,other.A);

        static bool HasInterior(Triangle t,V2 a,V2 b)
        {
            var edge=b-a;
            double tolerance=1e-8*edge.Length;
            return Math.Max(edge.Cross(t.A-a),Math.Max(edge.Cross(t.B-a),edge.Cross(t.C-a)))>tolerance;
        }
    }

    static (Bounds Bounds,List<Triangle> Triangles) Footprint(JunctionPlan plan)
    {
        var triangles=new List<Triangle>();
        foreach(var mesh in plan.Meshes)
        foreach(var (i,j,k) in mesh.Faces.Where(f=>f.A<mesh.PatchTopVertexCount&&f.B<mesh.PatchTopVertexCount&&f.C<mesh.PatchTopVertexCount))
        {
            var a=mesh.Vertices[i].XY+plan.Definition.Center;
            var b=mesh.Vertices[j].XY+plan.Definition.Center;
            var c=mesh.Vertices[k].XY+plan.Definition.Center;
            double area=(b-a).Cross(c-a);
            if(Math.Abs(area)<1e-10)continue;
            if(area<0)(b,c)=(c,b);
            triangles.Add(new(a,b,c,new(Math.Min(a.X,Math.Min(b.X,c.X)),Math.Min(a.Y,Math.Min(b.Y,c.Y)),
                Math.Max(a.X,Math.Max(b.X,c.X)),Math.Max(a.Y,Math.Max(b.Y,c.Y)))));
        }
        return (new(triangles.Min(t=>t.Bounds.Left),triangles.Min(t=>t.Bounds.Bottom),
            triangles.Max(t=>t.Bounds.Right),triangles.Max(t=>t.Bounds.Top)),triangles);
    }
}
