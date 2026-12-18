using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.Junctions;

public sealed class JunctionNetworkPlan
{
    public required List<RoadDefinition> Roads { get; init; }
    public required List<JunctionPlan> Junctions { get; init; }
}
public static class JunctionNetwork
{
    public static JunctionNetworkPlan Build(IEnumerable<RoadDefinition> sourceRoads,IEnumerable<JunctionDefinition> sourceJunctions,IEnumerable<Guid> seedRoadIds)
    {
        var roads=sourceRoads.ToDictionary(r=>r.Id,r=>RoadJson.Clone(r));var junctions=sourceJunctions.Select(RoadJson.Clone).ToList();var ids=seedRoadIds.ToHashSet();
        bool changed=true;while(changed){changed=false;foreach(var j in junctions)if(ids.Contains(j.RoadAId)||ids.Contains(j.RoadBId)){changed|=ids.Add(j.RoadAId);changed|=ids.Add(j.RoadBId);}}
        if(ids.Any(id=>!roads.ContainsKey(id)))throw new ArgumentException("A connected road definition is missing. Restore that road or remove the invalid intersection first.");
        var connected=junctions.Where(j=>ids.Contains(j.RoadAId)||ids.Contains(j.RoadBId)).ToList();var selected=ids.Select(id=>roads[id]).ToList();
        var known=junctions.Select(j=>j.Id).ToHashSet();
        foreach(var road in selected){if(road.JunctionCuts.Any(c=>!known.Contains(c.JunctionId)))throw new ArgumentException("A saved intersection definition is missing. Restore it before regenerating the network.");road.JunctionCuts=[];}
        // Endpoint matching can affect a second junction on the same road. Re-evaluate on the final profiles.
        bool stable=false;
        for(int iteration=0;iteration<10;iteration++)
        {
            var before=selected.SelectMany(r=>r.Profile.Points.Select(p=>p.Elevation)).ToArray();
            foreach(var j in connected)JunctionBuilder.Build(j,roads[j.RoadAId],roads[j.RoadBId]);
            var after=selected.SelectMany(r=>r.Profile.Points.Select(p=>p.Elevation)).ToArray();if(before.Zip(after,(a,b)=>Math.Abs(a-b)).All(d=>d<1e-7)){stable=true;break;}
        }
        if(!stable)throw new ArgumentException("Automatic branch elevations do not converge in this network. Disable endpoint matching and set the profiles explicitly.");
        var plans=connected.Select(j=>JunctionBuilder.Build(j,roads[j.RoadAId],roads[j.RoadBId])).ToList();
        foreach(var plan in plans)foreach(var cut in plan.Cuts)roads[cut.Key].JunctionCuts.Add(cut.Value);
        foreach(var road in selected){road.Validate();CorridorBuilder.Build(road);}
        // Disjoint cut ranges alone do not exclude overlapping corner returns on different roads.
        for(int i=0;i<plans.Count;i++)for(int k=i+1;k<plans.Count;k++)
        {
            var a=plans[i];var b=plans[k];double min=a.EffectiveSetback+b.EffectiveSetback;
            if((a.Definition.Center-b.Definition.Center).Length<min)throw new ArgumentException("Intersection envelopes are too close. Reduce setbacks or combine the junction design manually.");
        }
        return new(){Roads=selected,Junctions=plans};
    }
}
