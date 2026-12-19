using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;

namespace RoadDesigner.Core.Geometry;

public sealed record ReferenceTrace(string Name, double Station, double AxisElevation, List<V2> Points);

public sealed record RoadContact(RoadDefinition Road, double Station);

public static class RoadReferences
{
    static double Width(RoadDefinition road) => Math.Max(road.Section.Left.Sum(c => c.Width), road.Section.Right.Sum(c => c.Width));

    // Plot the complete normal section at each crossing on the active road's station axis.
    public static IEnumerable<ReferenceTrace> Crossings(RoadDefinition active, IEnumerable<RoadDefinition> roads)
    {
        foreach (var other in roads.Where(r => r.Id != active.Id))
        foreach (var hit in CrossingStations(active, other))
        {
            var normal = other.Alignment.At(hit.StationB).Tangent.Left;
            var (center, tangent) = active.Alignment.At(hit.StationA);
            double sine = normal.Dot(tangent);
            // In a tangential connection the transverse section has no station extent.
            // Display it at true offset scale, centred on the contact station.
            bool tangentContact=Math.Abs(sine)<.05;
            if(tangentContact)sine=1;
            double axis = tangentContact ? hit.StationA : hit.StationA + (other.Alignment.At(hit.StationB).Point + other.Origin.XY - center - active.Origin.XY).Dot(normal) / sine;
            double elevation = other.Profile.ElevationAt(hit.StationB);
            var points = new List<V2>();
            foreach (bool left in new[] { false, true })
            {
                var side = new List<V2>();
                double offset = 0;
                foreach (var component in left ? other.Section.Left : other.Section.Right)
                {
                    var (inner, outer) = Site.Heights(other, left, component, hit.StationB);
                    side.Add(new(axis + offset / sine, elevation + inner));
                    offset += component.Width * (left ? 1 : -1);
                    side.Add(new(axis + offset / sine, elevation + outer));
                }
                if (!left) side.Reverse();
                points.AddRange(side);
            }
            yield return new(other.Name, other.StartingStation + hit.StationB, elevation, points);
        }
    }

    static List<JunctionCandidate> CrossingStations(RoadDefinition active,RoadDefinition other)
    {
        var exact=JunctionFinder.Find(active,other,.001);
        if(exact.Count>0)return exact;
        return JunctionFinder.Find(active,other,Math.Max(Width(active),Width(other)));
    }

    public static IEnumerable<RoadContact> Contacts(RoadDefinition active,double station,IEnumerable<RoadDefinition> roads)
    {
        var center=active.Alignment.At(station).Point+active.Origin.XY;
        var trims=active.JunctionCuts.Where(c=>station>=c.Start&&station<=c.End).Select(c=>c.JunctionId).ToHashSet();
        foreach(var other in roads.Where(r=>r.Id!=active.Id)){
            var nearest=JunctionFinder.Project(other,center);
            if(nearest.Distance<=Width(other)+Width(active)||other.JunctionCuts.Any(c=>trims.Contains(c.JunctionId)))
                yield return new(other,nearest.Station);
        }
    }

    // Project the encountered road's longitudinal profile onto the station's offset axis.
    public static IEnumerable<ReferenceTrace> Longitudinals(RoadDefinition active, double station, IEnumerable<RoadDefinition> roads)
    {
        var (local, tangent) = active.Alignment.At(station);
        var center = local + active.Origin.XY;
        foreach (var contact in Contacts(active,station,roads))
        {
            var other=contact.Road;
            var hit=JunctionFinder.Project(other,center);
            var direction = other.Alignment.At(hit.Station).Tangent;
            double projection = direction.Dot(tangent.Left);
            if (Math.Abs(projection) < .01) continue;
            double middle = (hit.Point - center).Dot(tangent.Left);
            double first = hit.Station + (-active.Section.Right.Sum(c => c.Width) - middle) / projection;
            double last = hit.Station + (active.Section.Left.Sum(c => c.Width) - middle) / projection;
            double start = Math.Clamp(Math.Min(first,last), 0, other.Length);
            double end = Math.Clamp(Math.Max(first,last), 0, other.Length);
            if (end <= start) continue;
            var points = new List<V2>();
            for (int i = 0; i <= 64; i++)
            {
                double s = start + (end-start)*i/64;
                var delta = other.Alignment.At(s).Point + other.Origin.XY - center;
                points.Add(new(-delta.Dot(tangent.Left), other.Profile.ElevationAt(s)));
            }
            yield return new(other.Name, other.StartingStation + hit.Station, other.Profile.ElevationAt(hit.Station), points);
        }
    }
}
