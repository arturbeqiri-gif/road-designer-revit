using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;

namespace RoadDesigner.Core.Corridor;

public static class ParkingGeometry
{
    const double PaintWidth=.10;
    const double PaintMargin=.08;
    readonly record struct Row(double Station,V3 Inner,V3 Outer);

    public static int StallCount(RoadDefinition road,ParkingZone zone)
    {
        var rows=Rows(road,zone,CorridorBuilder.Stations(road));
        return Math.Min(zone.RequestedStalls??int.MaxValue,Count(zone,FullWidth(zone,rows).Distances[^1]));
    }

    public static double EndForStalls(RoadDefinition road,ParkingZone zone,int count)
    {
        if(count is <1 or >5000||!Enum.IsDefined(zone.Layout))
            throw new ArgumentException("Enter a stall count from 1 to 5000.");
        Metric.RequireFinite(zone.Start,zone.Transition,zone.StallWidth,zone.StallLength,zone.Angle);
        if(zone.Start<0||zone.Transition<.25||zone.StallWidth<.5||zone.StallLength<.5||
            zone.Layout==ParkingLayout.Angled&&(zone.Angle<15||zone.Angle>=90))
            throw new ArgumentException("Check the start station, taper, stall dimensions and angle.");
        var start=zone.Start+zone.Transition;
        var limit=road.Length-zone.Transition;
        if(start>=limit)throw new ArgumentException("There is no space for parking after this station.");
        double distance=count*zone.Pitch+Math.Abs(zone.Skew)+2*PaintMargin;
        // Allow the sampled curved pavement edge to be slightly shorter than its arc.
        distance+=Math.Max(.006,distance*.001);
        double offset=ParkingZone.Pavement(road,zone.Left).Sum(c=>c.Width)*(zone.Left?1:-1);
        double at=0;
        foreach(var segment in road.Alignment.Segments)
        {
            double next=at+segment.Length;
            double from=Math.Max(start,at),to=Math.Min(limit,next);
            at=next;
            if(to<=from)continue;
            double factor=segment.IsArc?1-Math.Sign(segment.Sweep)*offset/segment.Radius:1;
            if(factor<=0)throw new ArgumentException("The road edge cannot fit inside the curve.");
            double available=(to-from)*factor;
            if(distance<=available)return from+distance/factor+zone.Transition;
            distance-=available;
        }
        throw new ArgumentException("The requested stalls and end taper do not fit before the segment ends.");
    }

    internal static IEnumerable<ComponentMesh> Build(RoadDefinition road,ParkingZone zone,List<double> stations)
    {
        var rows=Rows(road,zone,stations);
        var (full,distances)=FullWidth(zone,rows);
        double frontage=distances[^1];
        int count=Count(zone,frontage);
        if(zone.RequestedStalls is { } requested){
            if(count<requested)throw new ArgumentException("The requested stalls do not fit. Recalculate the end station.");
            count=requested;
        }
        if(count==0)throw new ArgumentException("The parking zone needs room for at least one stall between its tapers.");
        if(zone.MarkStalls&&count>5000)throw new ArgumentException("Split the parking zone into shorter marking runs.");
        string side=zone.Left?"Left":"Right";
        yield return Strip(zone,rows,$"{side} parking",ComponentType.Parking,"Road Designer — Asphalt",.15);
        if(!zone.MarkStalls)yield break;

        double start=(frontage-count*zone.Pitch-Math.Abs(zone.Skew))/2+Math.Max(0,-zone.Skew);
        double inner=zone.ManeuverWidth+PaintMargin,outer=zone.Depth-PaintMargin;
        double lead=zone.Skew*PaintMargin/zone.StallDepth;
        double tail=zone.Skew-lead;
        for(int i=0;i<=count;i++)
        {
            double x=start+i*zone.Pitch;
            yield return Paint(new(x+lead,inner),new(x+tail,outer));
        }
        yield return Paint(new(start+lead,inner),new(start+lead+count*zone.Pitch,inner));
        yield return Paint(new(start+tail,outer),new(start+tail+count*zone.Pitch,outer));

        ComponentMesh Paint(V2 a,V2 b)
        {
            var delta=b-a;
            var half=delta.Unit.Left*(PaintWidth/2);
            int n=Math.Max(1,(int)Math.Ceiling(delta.Length/.35));
            var paint=new List<Row>(n+1);
            for(int i=0;i<=n;i++)
            {
                var center=a+delta*(i/(double)n);
                var first=Surface(center-half);
                var last=Surface(center+half);
                paint.Add(new(first.Station,first.Point,last.Point));
            }
            return Strip(zone,paint,$"{side} parking markings",ComponentType.Marking,"Road Designer - White paint",.004);
        }

        (double Station,V3 Point) Surface(V2 point)
        {
            int index=Array.BinarySearch(distances,point.X);
            int i=Math.Clamp(index>=0?index:~index-1,0,distances.Length-2);
            double t=Math.Clamp((point.X-distances[i])/(distances[i+1]-distances[i]),0,1);
            double lateral=Math.Clamp(point.Y/zone.Depth,0,1);
            var a=full[i];var b=full[i+1];
            // Evaluate the same pair of top triangles used by the bay slab.
            var p=t>=lateral?a.Inner*(1-t)+b.Inner*(t-lateral)+b.Outer*lateral:
                a.Inner*(1-lateral)+a.Outer*(lateral-t)+b.Outer*t;
            return (a.Station+(b.Station-a.Station)*t,p+new V3(0,0,.008));
        }
    }

    static int Count(ParkingZone zone,double frontage)=>
        (int)Math.Max(0,Math.Floor((frontage-Math.Abs(zone.Skew)-2*PaintMargin+1e-8)/zone.Pitch));

    static List<Row> Rows(RoadDefinition road,ParkingZone zone,List<double> stations)
    {
        var pavement=ParkingZone.Pavement(road,zone.Left);
        if(pavement.Count==0)throw new ArgumentException("Parking needs a paved road edge.");
        double offset=pavement.Sum(c=>c.Width),sign=zone.Left?1:-1;
        var junctionEdges=road.JunctionCuts.Where(c=>c.CenterStation.HasValue&&
            (zone.Left?c.OpenLeftForParking:c.OpenRightForParking)&&zone.Start<c.End&&zone.End>c.Start)
            .Select(c=>(Cut:c,Stations:JunctionStations(c.Start,c.CenterStation!.Value,c.End))).ToList();
        var priority=new[]{zone.Start+zone.Transition,zone.End-zone.Transition}.Concat(junctionEdges.SelectMany(j=>j.Stations));
        return JoinStations(zone.Start,zone.End,priority,stations)
            .Select(station=>{
                double width=zone.WidthAt(station);
                var a=Pavement(station);
                var junction=junctionEdges.FirstOrDefault(j=>j.Cut.Start<station&&station<j.Cut.End);
                if(junction.Stations!=null){
                    int index=Array.BinarySearch(junction.Stations,station);
                    if(index<0){
                        int upper=~index;
                        double from=junction.Stations[upper-1],to=junction.Stations[upper];
                        double t=(station-from)/(to-from);
                        a=Pavement(from)*(1-t)+Pavement(to)*t;
                    }
                }
                var b=road.Alignment.Offset(station,sign*(offset+width));
                double z=road.Profile.ElevationAt(station)+Site.Heights(road,zone.Left,pavement[^1],station).outer;
                return new Row(station,a,width<1e-8?a:new(b.X,b.Y,z+width*zone.SlopePercent/100));
            }).ToList();

        V3 Pavement(double station){
            var p=road.Alignment.Offset(station,sign*offset);
            return new(p.X,p.Y,road.Profile.ElevationAt(station)+Site.Heights(road,zone.Left,pavement[^1],station).outer);
        }
    }

    internal static List<double> JoinStations(double from,double to,IEnumerable<double> priority,IEnumerable<double> regular)
    {
        const double clearance=.003;
        var result=new SortedSet<double>{from,to};
        foreach(double d in priority.Concat(regular))
            if(d>from&&d<to&&result.GetViewBetween(d-clearance,d+clearance).Count==0)result.Add(d);
        return result.ToList();
    }

    internal static double[] JunctionStations(double start,double middle,double end)
    {
        return Leg(start,middle).Concat(Leg(middle,end).Skip(1)).ToArray();

        static IEnumerable<double> Leg(double from,double to)
        {
            int count=Math.Max(1,(int)Math.Ceiling((to-from)/.5));
            return Enumerable.Range(0,count+1).Select(i=>from+(to-from)*i/count);
        }
    }

    static (List<Row> Rows,double[] Distances) FullWidth(ParkingZone zone,List<Row> rows)
    {
        var full=rows.Where(r=>r.Station>=zone.Start+zone.Transition-1e-8&&r.Station<=zone.End-zone.Transition+1e-8).ToList();
        var distances=new double[full.Count];
        for(int i=1;i<full.Count;i++)distances[i]=distances[i-1]+(full[i].Inner.XY-full[i-1].Inner.XY).Length;
        return (full,distances);
    }

    static ComponentMesh Strip(ParkingZone zone,IReadOnlyList<Row> rows,string name,ComponentType type,string material,double thickness)
    {
        var mesh=new ComponentMesh{ComponentId=zone.Id,SourceComponentIds=[zone.Id],Component=name,Type=type,
            Material=material,Thickness=thickness,Start=Math.Min(rows[0].Station,rows[^1].Station),End=Math.Max(rows[0].Station,rows[^1].Station)};
        var indices=new List<(int Inner,int Outer)>();
        foreach(var row in rows)
        {
            int inner=mesh.Vertices.Count,outer=inner;
            if(type==ComponentType.Parking){mesh.ParkingRowStarts.Add(inner);mesh.RowStations.Add(row.Station);}
            mesh.Vertices.Add(row.Inner);
            if((row.Outer.XY-row.Inner.XY).Length>1e-7){outer++;mesh.Vertices.Add(row.Outer);}
            indices.Add((inner,outer));
        }
        int n=mesh.PatchTopVertexCount=mesh.Vertices.Count;
        mesh.Vertices.AddRange(mesh.Vertices.Take(n).Select(p=>p-new V3(0,0,thickness)).ToArray());
        for(int i=1;i<indices.Count;i++)
        {
            var a=indices[i-1];var b=indices[i];
            Face(a.Inner,b.Inner,b.Outer);
            Face(a.Inner,b.Outer,a.Outer);
        }
        mesh.PatchBoundary=indices.Select(i=>i.Inner).Concat(indices.AsEnumerable().Reverse().Select(i=>i.Outer)).Distinct().ToList();
        for(int i=0;i<mesh.PatchBoundary.Count;i++)
        {
            int a=mesh.PatchBoundary[i],b=mesh.PatchBoundary[(i+1)%mesh.PatchBoundary.Count];
            mesh.Faces.AddRange([(a,n+a,n+b),(a,n+b,b)]);
        }
        if(mesh.Faces.Sum(f=>mesh.Vertices[f.A].Dot(mesh.Vertices[f.B].Cross(mesh.Vertices[f.C])))<0)
            for(int i=0;i<mesh.Faces.Count;i++){var f=mesh.Faces[i];mesh.Faces[i]=(f.A,f.C,f.B);}
        if(mesh.Volume<=1e-8)throw new ArgumentException("Degenerate parking geometry. Check the alignment and dimensions.");
        return mesh;

        void Face(int a,int b,int c)
        {
            if(a==b||a==c||b==c)return;
            mesh.Faces.Add((a,b,c));mesh.Faces.Add((n+a,n+c,n+b));
            mesh.SurfaceArea+=(mesh.Vertices[b]-mesh.Vertices[a]).Cross(mesh.Vertices[c]-mesh.Vertices[a]).Length/2;
        }
    }
}
