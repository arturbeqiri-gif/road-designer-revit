using System.Security.Cryptography;
using System.Text;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.Junctions;

public static partial class JunctionBuilder
{
    sealed class Side
    {
        public required List<SectionComponent> Pavement;
        public required List<SectionComponent> Bands;
        public SectionComponent? Curb=>Bands.FirstOrDefault(c=>c.Type==ComponentType.Curb);
        public SectionComponent? Walk=>Bands.FirstOrDefault(c=>c.Type==ComponentType.Sidewalk);
        public double Width=>Pavement.Sum(c=>c.Width);

        public double OutsideWidth=>Bands.Sum(c=>c.Width);
    }
    sealed class Arm
    {
        public required RoadDefinition Road;
        public double CenterStation,CutDistance,Available,MinimumDistance=.05;
        public double CutStation=>CenterStation+Sign*CutDistance;
        public int Sign;
        public V2 Direction=>Tangent(CutDistance);
        public V2 CenterDirection=>Tangent(0);
        public required Side Left,Right;
        public V2 Center=>Road.Alignment.At(CutStation).Point+Road.Origin.XY;
        public V2 Edge(bool left)=>Center+Direction.Left*(left?Left.Width:-Right.Width);
        public V2 Tangent(double d)=>Road.Alignment.At(Math.Clamp(CenterStation+Sign*d,0,Road.Length)).Tangent*Sign;
        public V2 Point(double d,bool left)=>Road.Alignment.At(Math.Clamp(CenterStation+Sign*d,0,Road.Length)).Point+Road.Origin.XY+Tangent(d).Left*(left?Left.Width:-Right.Width);
        public V2 Normal(double d,bool left)=>Tangent(d).Left*(left?1:-1);
        double LocalHeight(double station,bool left,SectionComponent component)=>
            Site.Heights(Road,Sign>0?left:!left,component,station).outer;
        public double Height(double d,bool left)
        {
            double s=Math.Clamp(CenterStation+Sign*d,0,Road.Length);
            return Road.Profile.ElevationAt(s)+LocalHeight(s,left,(left?Left:Right).Pavement[^1]);
        }
        public double EdgeZ(V2 world,bool left)
        {double station=JunctionFinder.Project(Road,world).Station;return Road.Profile.ElevationAt(station)+LocalHeight(station,left,(left?Left:Right).Pavement[^1]);}
        public List<V3> CutLine()
        {
            var list=new List<V3>();double z=Road.Profile.ElevationAt(CutStation),offset=0,height=0;
            var right=new List<V3>{new(Center.X,Center.Y,z)};
            foreach(var c in Right.Pavement){offset+=c.Width;height=LocalHeight(CutStation,false,c);var p=Center-Direction.Left*offset;right.Add(new(p.X,p.Y,z+height));}
            right.Reverse();list.AddRange(right);offset=height=0;
            foreach(var c in Left.Pavement){offset+=c.Width;height=LocalHeight(CutStation,true,c);var p=Center+Direction.Left*offset;list.Add(new(p.X,p.Y,z+height));}
            return list;
        }
    }
    readonly record struct EdgePoint(V2 Point,V2 Normal,double Z,double Blend);

    public static JunctionPlan Build(JunctionDefinition definition,RoadDefinition a,RoadDefinition b)
        =>Build(definition,new Dictionary<Guid,RoadDefinition>{{a.Id,a},{b.Id,b}});

    public static JunctionPlan Build(JunctionDefinition definition,IReadOnlyDictionary<Guid,RoadDefinition> roads)
        =>Build(definition,roads,null);

    internal static JunctionPlan Build(JunctionDefinition definition,IReadOnlyDictionary<Guid,RoadDefinition> roads,
        IReadOnlyDictionary<Guid,(double Start,double End)>? approachLimits)
    {
        var j=RoadJson.Clone(definition);j.DesignNotes=[];
        Metric.RequireFinite(j.Setback,j.CurbRadius,j.EndpointSnap,j.MaximumElevationDifference,j.Center.X,j.Center.Y);
        var members=j.ConnectedRoadIds().ToList();
        if(j.Version is not (1 or JunctionDefinition.MultiRoadVersion)||j.Id==Guid.Empty||string.IsNullOrWhiteSpace(j.Name)||members.Distinct().Count()!=members.Count||
            members.Any(id=>!roads.ContainsKey(id)))throw new ArgumentException("Invalid intersection definition or road references.");
        if(members.Count>2)j.Version=JunctionDefinition.MultiRoadVersion;
        var a=roads[j.RoadAId];var b=roads[j.RoadBId];
        foreach(var id in members)roads[id].Validate();
        if(j.Setback<3||j.CurbRadius<0.5||j.Setback>250||j.EndpointSnap<0||j.EndpointSnap>5||j.MaximumElevationDifference<0||j.MaximumElevationDifference>1)throw new ArgumentException("Use setbacks 3–250 m, radius ≥ 0.5 m, endpoint snap 0–5 m and elevation tolerance 0–1 m.");
        var hits=JunctionFinder.Find(a,b,j.EndpointSnap);if(hits.Count==0)throw new ArgumentException("The axes do not intersect or meet within the endpoint snap distance.");
        var hit=hits.OrderBy(h=>(h.Center-j.Center).Length).First();
        double Snap(RoadDefinition road,double s)=>s<=j.EndpointSnap?0:road.Length-s<=j.EndpointSnap?road.Length:s;
        hit=hit with{StationA=Snap(a,hit.StationA),StationB=Snap(b,hit.StationB)};
        if((hit.Center-j.Center).Length>Math.Max(10,j.Setback))throw new ArgumentException("The intersection moved too far from its saved position. Recreate the connection.");
        j.Center=hit.Center;j.StationA=hit.StationA;j.StationB=hit.StationB;
        bool End(RoadDefinition road,double s)=>s<0.001||road.Length-s<0.001;
        bool endA=End(a,hit.StationA),endB=End(b,hit.StationB);
        int omitB=!endA&&!endB?ShortOverrun(b,hit.StationB):0;
        if(endA&&endB)throw new ArgumentException("This connection has only two arms. T/Y branches require one road endpoint on the interior of the other road; X requires both interiors.");
        if(j.MatchBranchElevation&&(endA||endB||omitB!=0))
        {
            var branch=endA?a:b;double s=endA?hit.StationA:hit.StationB,z=(endA?b:a).Profile.ElevationAt(endA?hit.StationB:hit.StationA);
            MatchElevation(branch,s,z);
        }
        double elevationA=a.Profile.ElevationAt(hit.StationA),elevationB=b.Profile.ElevationAt(hit.StationB);
        CheckElevation(elevationA,elevationB);
        var mainRoad=endA?b:a;
        double mainElevation=endA?elevationB:elevationA;
        var stations=new Dictionary<Guid,double>{{a.Id,hit.StationA},{b.Id,hit.StationB}};
        var arms=new List<Arm>();Add(a,hit.StationA);Add(b,hit.StationB,omitB);
        foreach(var id in j.AdditionalRoadIds)
        {
            var branch=roads[id];
            var branchHit=JunctionFinder.Find(mainRoad,branch,j.EndpointSnap).Where(h=>(h.Center-j.Center).Length<=.05)
                .OrderBy(h=>(h.Center-j.Center).Length).Cast<JunctionCandidate?>().FirstOrDefault();
            if(branchHit is not { } connection)throw new ArgumentException($"Road '{branch.Name}' must meet the main road at the existing intersection.");
            double station=Snap(branch,connection.StationB);
            int omit=End(branch,station)?0:ShortOverrun(branch,station);
            if(j.MatchBranchElevation&&(End(branch,station)||omit!=0))MatchElevation(branch,station,mainElevation);
            CheckElevation(mainElevation,branch.Profile.ElevationAt(station));
            stations.Add(id,station);
            Add(branch,station,omit);
        }
        arms=arms.OrderBy(arm=>Math.Atan2(arm.CenterDirection.Y,arm.CenterDirection.X)).ToList();
        var fittings=new Fillet?[arms.Count];
        var radii=Enumerable.Repeat(j.CurbRadius,arms.Count).ToArray();
        for(int i=0;i<arms.Count;i++)
        {
            var arm=arms[i];var next=arms[(i+1)%arms.Count];
            if(arm.Road.Id==next.Road.Id&&arm.Sign!=next.Sign)continue;
            double outside=Math.Max(arm.Left.OutsideWidth,next.Right.OutsideWidth);
            if(j.AutoFitApproaches && radii[i]<=outside+.1){
                radii[i]=outside+.25;
                j.DesignNotes.Add($"Corner {i+1}: radius increased to {radii[i]:F2} m to clear the wider section.");
            }
            var fit=FitReturn(arm,next,radii[i]);fittings[i]=fit;
            double transition=Math.Max(3,radii[i]);
            Adjust(arm,fit.A,transition);Adjust(next,fit.B,transition);
        }
        if(approachLimits!=null){
            foreach(var arm in arms.Where(a=>approachLimits.ContainsKey(a.Road.Id))){
                var limit=approachLimits[arm.Road.Id];
                double available=arm.Sign<0?arm.CenterStation-limit.Start:limit.End-arm.CenterStation;
                if(available<arm.MinimumDistance-1e-8)
                    throw new ArgumentException($"The curb returns on '{arm.Road.Name}' overlap between nearby intersections.");
                arm.CutDistance=Math.Min(arm.CutDistance,available);
            }
            j.DesignNotes.Add("Facing approaches fitted to the neighboring intersection. Curb radii retained.");
        }
        if(arms.Any(arm=>Math.Abs(arm.CutDistance-j.Setback)>0.01))j.DesignNotes.Add($"Approaches fitted automatically: {string.Join(", ",arms.Select(arm=>$"{arm.Road.Name} {(arm.Sign>0?"+":"−")} {arm.CutDistance:F2} m"))}.");
        var allSides=arms.SelectMany(arm=>new[]{arm.Left,arm.Right}).ToList();double thickness=allSides[0].Pavement[0].Thickness;
        if(allSides.SelectMany(s=>s.Pavement).Any(c=>Math.Abs(c.Thickness-thickness)>1e-6))throw new ArgumentException("Connected pavement components must have the same thickness for a continuous intersection slab.");
        string pavementMaterial=Parse(a.Section.Left).Pavement[0].Material;
        if(allSides.SelectMany(s=>s.Pavement).Any(c=>c.Material!=pavementMaterial))j.DesignNotes.Add($"Intersection pavement uses the main road material: {pavementMaterial}. Approach materials are retained outside the junction.");
        var ring=new List<V3>();var returns=new List<ComponentMesh>();
        var openParkingSides=new HashSet<(Guid Road,bool Left)>();
        for(int i=0;i<arms.Count;i++)
        {
            var arm=arms[i];var next=arms[(i+1)%arms.Count];foreach(var p in arm.CutLine())Append(p);
            bool throughParking=false;
            if(fittings[i]==null){
                bool left=arm.Sign>0;
                openParkingSides.Add((arm.Road.Id,left));
                double start=Math.Min(arm.CutStation,next.CutStation),end=Math.Max(arm.CutStation,next.CutStation);
                if(arm.Road.ParkingZones.Any(z=>z.Left==left&&z.Start-z.Transition<=end&&z.End+z.Transition>=start)){
                    BuildThroughParkingEdge(arm.Road,left,start,arm.CenterStation,end,i);
                    throughParking=true;
                }
            }
            var path=Return(arm,next,radii[i],fittings[i]);
            var graded=path.Select((p,k)=>p with {Z=GradeRail(path,k,arm,next,
                station=>arm.Road.Profile.ElevationAt(station)+Site.Heights(arm.Road,arm.Sign>0,arm.Left.Pavement[^1],station).outer,
                station=>next.Road.Profile.ElevationAt(station)+Site.Heights(next.Road,next.Sign<0,next.Right.Pavement[^1],station).outer)}).ToList();
            path=graded;
            var gutterEdge=throughParking?null:BuildBands(arm,next,path,i);
            foreach(var p in gutterEdge??path.Select(p=>new V3(p.Point.X,p.Point.Y,p.Z)).ToList())Append(p);
        }
        if((ring[0]-ring[^1]).Length<1e-7)ring.RemoveAt(ring.Count-1);
        List<(int A,int B,int C)> triangles;
        try{triangles=PolygonTriangulator.Triangulate(ring.Select(p=>p.XY-j.Center).ToList());}
        catch(ArgumentException ex){throw new ArgumentException($"'{j.Name}': {ex.Message}",ex);}
        ImproveGrading(triangles,ring);
        var patch=new ComponentMesh{ComponentId=Id(j.Id,"pavement"),Type=ComponentType.TrafficLane,Thickness=thickness,Component="Intersection pavement",Material=pavementMaterial,PatchTopVertexCount=ring.Count+1,Start=0,End=0};
        double centerZ=stations.Average(pair=>roads[pair.Key].Profile.ElevationAt(pair.Value));
        patch.Vertices.Add(new(0,0,centerZ));patch.Vertices.AddRange(ring.Select(p=>new V3(p.X-j.Center.X,p.Y-j.Center.Y,p.Z)));
        int n=patch.PatchTopVertexCount;patch.Vertices.AddRange(patch.Vertices.ToArray().Select(p=>p-new V3(0,0,thickness)));
        for(int i=0;i<ring.Count;i++)
        {
            int x=i+1,y=(i+1)%ring.Count+1;patch.PatchBoundary.Add(x);patch.Faces.Add((x,n+x,n+y));patch.Faces.Add((x,n+y,y));
        }
        double Slope(V3 a,V3 b,V3 c){
            var normal=(b-a).Cross(c-a);
            return Math.Sqrt(normal.X*normal.X+normal.Y*normal.Y)/Math.Abs(normal.Z)*100;
        }
        bool star=Enumerable.Range(0,ring.Count).All(i=>
            (ring[(i+1)%ring.Count].XY-ring[i].XY).Cross(j.Center-ring[i].XY)>1e-7 &&
            Slope(new(j.Center.X,j.Center.Y,centerZ),ring[i],ring[(i+1)%ring.Count])<=25);
        bool inserted=star;
        if(star){for(int i=0;i<ring.Count;i++)Top(0,i+1,(i+1)%ring.Count+1);}
        else
        {
            var containing=triangles.FirstOrDefault(f=>PolygonTriangulator.Inside(new(0,0),patch.Vertices[f.A+1].XY,patch.Vertices[f.B+1].XY,patch.Vertices[f.C+1].XY));
            var pa=patch.Vertices[containing.A+1];var pb=patch.Vertices[containing.B+1];var pc=patch.Vertices[containing.C+1];var ab=pb.XY-pa.XY;var ac=pc.XY-pa.XY;var q=pa.XY*-1;double determinant=ab.Cross(ac);
            double actualZ=pa.Z+q.Cross(ac)/determinant*(pb.Z-pa.Z)+ab.Cross(q)/determinant*(pc.Z-pa.Z);
            patch.Vertices[0]=new(0,0,actualZ);patch.Vertices[n]=new(0,0,actualZ-thickness);
            j.DesignNotes.Add($"Curved junction grading uses boundary-derived centre elevation {actualZ:F3} m (source profile centre {centerZ:F3} m).");
            foreach(var f in triangles)
            {
                int x=f.A+1,y=f.B+1,z=f.C+1;
                if(PolygonTriangulator.Inside(new(0,0),patch.Vertices[x].XY,patch.Vertices[y].XY,patch.Vertices[z].XY))
                {inserted=true;Top(x,y,0);Top(y,z,0);Top(z,x,0);}else Top(x,y,z);
            }
        }
        if(!inserted)throw new ArgumentException("The selected connection centre lies outside its pavement outline. Reduce return radius or change the approach geometry.");
        void Top(int x,int y,int z){if((patch.Vertices[y].XY-patch.Vertices[x].XY).Cross(patch.Vertices[z].XY-patch.Vertices[x].XY)<1e-9)return;patch.Faces.Add((x,y,z));patch.Faces.Add((n+x,n+z,n+y));patch.SurfaceArea+=(patch.Vertices[y]-patch.Vertices[x]).Cross(patch.Vertices[z]-patch.Vertices[x]).Length/2;}
        Orient(patch);
        double maximumSlope=patch.Faces.Where(f=>f.A<n&&f.B<n&&f.C<n).Max(f=>{var normal=(patch.Vertices[f.B]-patch.Vertices[f.A]).Cross(patch.Vertices[f.C]-patch.Vertices[f.A]);return Math.Sqrt(normal.X*normal.X+normal.Y*normal.Y)/Math.Abs(normal.Z)*100;});
        if(!double.IsFinite(maximumSlope))throw new ArgumentException("Intersection grading contains a vertical or degenerate pavement face. Adjust the approach geometry.");
        if(maximumSlope>25)j.DesignNotes.Add($"Steep pavement: {maximumSlope:F2}%. Review the longitudinal profiles and cross slopes before applying.");
        var cuts=new Dictionary<Guid,JunctionCut>();
        var minimumCuts=new Dictionary<Guid,(double Station,double Start,double End)>();
        foreach(var (id,station) in stations)
        {
            var used=arms.Where(x=>x.Road.Id==id).ToList();
            var negative=used.FirstOrDefault(x=>x.Sign<0);var positive=used.FirstOrDefault(x=>x.Sign>0);
            var start=negative!=null?station-negative.CutDistance:0;
            var end=positive!=null?station+positive.CutDistance:roads[id].Length;
            cuts[id]=new(){JunctionId=j.Id,Start=start,End=end,CenterStation=station,
                OpenLeftForParking=openParkingSides.Contains((id,true)),OpenRightForParking=openParkingSides.Contains((id,false))};
            minimumCuts[id]=(station,
                j.AutoFitApproaches&&negative!=null?station-negative.MinimumDistance:start,
                j.AutoFitApproaches&&positive!=null?station+positive.MinimumDistance:end);
        }
        string kind=members.Count>2?$"{arms.Count}-arm intersection":arms.Count==4?"X crossing":
            Math.Abs(arms.First(x=>x.Road.Id==(endA?a.Id:b.Id)).CenterDirection.Dot((endA?b:a).Alignment.At(endA?hit.StationB:hit.StationA).Tangent))<0.1?"T branch":"Y branch";
        return new(){Definition=j,Meshes=new[]{patch}.Concat(returns).ToList(),Cuts=cuts,MinimumCuts=minimumCuts,ArmCount=arms.Count,MaximumSurfaceSlopePercent=maximumSlope,EffectiveSetback=arms.Max(arm=>arm.CutDistance),Kind=kind};

        int ShortOverrun(RoadDefinition road,double station)
        {
            if(!j.TrimShortBranchOverrun)return 0;
            double before=station,after=road.Length-station;
            double threshold=1.5*(j.CurbRadius+Math.Max(Parse(road.Section.Left).Width,Parse(road.Section.Right).Width));
            if(Math.Min(before,after)>=threshold||Math.Max(before,after)<=threshold)return 0;
            j.DesignNotes.Add($"T connection: {Math.Min(before,after):F2} m branch overrun is omitted from generated geometry. Its source alignment is retained.");
            return before<after?-1:1;
        }
        void MatchElevation(RoadDefinition road,double station,double elevation)
        {
            var point=road.Profile.Points.FirstOrDefault(p=>Math.Abs(p.Station-station)<1e-6);
            if(point==null){
                if(road.Profile.Points.Any(p=>p.CurveLength>0&&Math.Abs(p.Station-station)<p.CurveLength/2))
                    throw new ArgumentException("The branch connection is inside a vertical curve. Adjust that curve or disable automatic elevation matching.");
                point=new(){Station=station};road.Profile.Points.Add(point);road.Profile.Points.Sort((x,y)=>x.Station.CompareTo(y.Station));
            }
            point.Elevation=elevation;road.Profile.Validate(road.Length);
        }
        void CheckElevation(double first,double second)
        {
            if(Math.Abs(first-second)>j.MaximumElevationDifference+1e-8)
                throw new ArgumentException("Road elevations differ beyond the intersection tolerance. Adjust their profiles; grade-separated crossings are not joined automatically.");
        }
        void Add(RoadDefinition road,double station,int omit=0)
        {
            foreach(int sign in new[]{-1,1})
            {
                if(sign==omit)continue;
                double available=sign<0?station:road.Length-station;if(available<0.001)continue;
                available=Math.Min(250,available-0.05);if(available<0.25)throw new ArgumentException($"Road '{road.Name}' has an approach shorter than 0.3 m. Trim its overrun or extend the road.");
                if(!j.AutoFitApproaches&&available<j.Setback)throw new ArgumentException($"Road '{road.Name}' is too short for the requested setback. Enable automatic fitting or reduce setback.");
                arms.Add(new(){Road=road,CenterStation=station,CutDistance=Math.Min(j.Setback,available),Available=available,Sign=sign,Left=Parse(sign>0?road.Section.Left:road.Section.Right),Right=Parse(sign>0?road.Section.Right:road.Section.Left)});
            }
        }
        void Adjust(Arm arm,double tangent,double transition)
        {
            arm.MinimumDistance=Math.Max(arm.MinimumDistance,tangent+.05);
            double desired=tangent+transition+.25;
            if(arm.MinimumDistance>arm.Available)
                throw new ArgumentException($"The {j.CurbRadius:F2} m curb radius does not fit on '{arm.Road.Name}'. Reduce the radius or extend that approach.");
            if(!j.AutoFitApproaches&&desired>arm.CutDistance)
                throw new ArgumentException($"Setback is too small for radius {j.CurbRadius:F2} m. Enable automatic approach fitting or increase setback to at least {desired:F2} m.");
            arm.CutDistance=Math.Max(arm.CutDistance,Math.Min(desired,arm.Available));
        }
        void Append(V3 p){if(ring.Count==0||(ring[^1]-p).Length>1e-7)ring.Add(p);}
        void BuildThroughParkingEdge(RoadDefinition road,bool left,double from,double middle,double to,int index)
        {
            var side=Parse(left?road.Section.Left:road.Section.Right);
            var zones=road.ParkingZones.Where(z=>z.Left==left).ToArray();
            var roadside=new ParkingRoadside(road,left,side.Width,zones);
            var samplingRoad=RoadJson.Clone(road);
            samplingRoad.JunctionCuts.Add(new(){JunctionId=j.Id,Start=from,End=to});
            var priority=zones.SelectMany(z=>new[]{z.Start,z.Start+z.Transition,z.End-z.Transition,z.End})
                .Concat(ParkingGeometry.JunctionStations(from,middle,to));
            var samples=ParkingGeometry.JoinStations(from,to,priority,CorridorBuilder.Stations(samplingRoad));
            var frames=samples.Select(roadside.At).ToList();
            double offset=0;
            var counts=new Dictionary<ComponentType,int>();
            foreach(var component in side.Bands)
            {
                var values=new List<(V3 Near,V3 Far,double Width,double Depth)>();
                for(int i=0;i<samples.Count;i++){
                    double station=samples[i];
                    var frame=frames[i];
                    var near=frame.Edge+frame.Normal*offset-j.Center;
                    var far=frame.Edge+frame.Normal*(offset+component.Width)-j.Center;
                    var heights=Site.Heights(road,left,component,station);
                    double z=road.Profile.ElevationAt(station)+frame.Rise;
                    values.Add((new(near.X,near.Y,z+heights.inner),new(far.X,far.Y,z+heights.outer),component.Width,component.Thickness));
                }
                int ordinal=counts.GetValueOrDefault(component.Type);
                counts[component.Type]=ordinal+1;
                string key=ordinal==0&&component.Type is ComponentType.Curb or ComponentType.Sidewalk?
                    (component.Type==ComponentType.Curb).ToString():$"{component.Type}/{ordinal}";
                var mesh=new ComponentMesh{ComponentId=Id(j.Id,$"{index}/{key}"),Type=component.Type,
                    Component=$"{component.Type} return {index+1}",Material=component.Material,Thickness=component.Thickness,
                    RequiresFloor=component.Type is ComponentType.Curb or ComponentType.Gutter or ComponentType.Sidewalk};
                CloseStrip(mesh,values);
                mesh.RowStations.AddRange(samples);mesh.Start=from;mesh.End=to;
                returns.Add(mesh);offset+=component.Width;
            }
        }
        List<V3>? BuildBands(Arm arm,Arm nextArm,List<EdgePoint> path,int index)
        {
            var left=arm.Left;var right=nextArm.Right;
            if(fittings[index]!=null && radii[index]<=Math.Max(left.OutsideWidth,right.OutsideWidth)+0.1)throw new ArgumentException("Curb radius must exceed the combined curb and sidewalk width by at least 0.1 m.");
            double Mix(double x,double y,double t)=>x+(y-x)*t;
            // Align the ordered outer bands. Missing components taper to zero width.
            var l=left.Bands;var r=right.Bands;
            var matches=new int[l.Count+1,r.Count+1];
            for(int x=l.Count-1;x>=0;x--)
            for(int y=r.Count-1;y>=0;y--)
                matches[x,y]=l[x].Type==r[y].Type?1+matches[x+1,y+1]:Math.Max(matches[x+1,y],matches[x,y+1]);
            double Rise(SectionComponent c)=>c.ElevationOffset+c.Width*c.SlopePercent/100;
            int li=0,ri=0;
            var counts=new Dictionary<ComponentType,int>();
            var pendingCurbs=new Dictionary<bool,(ComponentMesh Mesh,SectionComponent Component)>();
            var continuousCurbBacks=new Dictionary<SectionComponent,List<V3>>();
            (ComponentMesh Mesh,List<(V3 Near,V3 Far,double Width,double Depth)> Samples)? gutterReturn=null;
            List<V3>? pavementEdge=null;
            while(li<l.Count||ri<r.Count)
            {
                double lw=l.Take(li).Sum(c=>c.Width),rw=r.Take(ri).Sum(c=>c.Width);
                double lh=l.Take(li).Sum(Rise),rh=r.Take(ri).Sum(Rise);
                SectionComponent? first=null,last=null;
                if(li<l.Count&&ri<r.Count&&l[li].Type==r[ri].Type){first=l[li++];last=r[ri++];}
                else if(ri==r.Count||li<l.Count&&matches[li+1,ri]>=matches[li,ri+1])first=l[li++];
                else last=r[ri++];
                var source=first??last!;double firstThickness=first?.Thickness??source.Thickness,lastThickness=last?.Thickness??source.Thickness;
                var kind=source.Type;
                int ordinal=counts.GetValueOrDefault(kind);counts[kind]=ordinal+1;
                string key=ordinal==0&&kind is ComponentType.Curb or ComponentType.Sidewalk
                    ?(kind==ComponentType.Curb).ToString():$"{kind}/{ordinal}";
                var mesh=new ComponentMesh{ComponentId=Id(j.Id,$"{index}/{key}"),Component=$"{kind} return {index+1}",Type=kind,Thickness=source.Thickness,HasVariableThickness=Math.Abs(firstThickness-lastThickness)>1e-6,Material=source.Material};
                if(kind is ComponentType.Curb or ComponentType.Sidewalk && (first==null||last==null) && fittings[index]!=null){
                    bool fromFirst=first!=null;
                    var sourceBands=fromFirst?l:r;
                    var owner=fromFirst?arm:nextArm;
                    int bandIndex=(fromFirst?li:ri)-1;
                    if(kind==ComponentType.Sidewalk && bandIndex>0 &&
                        continuousCurbBacks.TryGetValue(sourceBands[bandIndex-1],out var curbBack)){
                        mesh.Component="Sidewalk rounded end "+(index+1);
                        RoundedBandEnd(mesh,owner,fromFirst,source,fromFirst?lw:rw,curbBack,j.Center,followCurbBack:true);
                        returns.Add(mesh);j.DesignNotes.Add($"Return {index+1}: Sidewalk ends at the curb back on the rounded return.");
                        continue;
                    }
                    if(kind==ComponentType.Curb && sourceBands.Skip(fromFirst?li:ri).FirstOrDefault()?.Type==ComponentType.Sidewalk){
                        mesh.Component="Curb rounded end "+(index+1);
                        pendingCurbs.Add(fromFirst,(mesh,source));
                        continue;
                    }
                    double gutterLeft=l.TakeWhile(c=>c.Type is not (ComponentType.Curb or ComponentType.Sidewalk)).Sum(c=>c.Width);
                    double gutterRight=r.TakeWhile(c=>c.Type is not (ComponentType.Curb or ComponentType.Sidewalk)).Sum(c=>c.Width);
                    bool curbAlongBoundary=kind==ComponentType.Sidewalk&&pendingCurbs.ContainsKey(fromFirst);
                    double GutterHeight(Arm approach,bool isLeft,double station){
                        var side=isLeft?approach.Left:approach.Right;
                        var edge=side.Bands.TakeWhile(c=>c.Type is not (ComponentType.Curb or ComponentType.Sidewalk)).LastOrDefault()??side.Pavement[^1];
                        return approach.Road.Profile.ElevationAt(station)+Site.Heights(approach.Road,approach.Sign>0?isLeft:!isLeft,edge,station).outer;
                    }
                    var cut=path.Select((p,k)=>{
                        double t=p.Blend;t=t*t*(3-2*t);
                        var xy=p.Point+p.Normal*Mix(gutterLeft,gutterRight,t);
                        double z=curbAlongBoundary?GradeRail(path,k,arm,nextArm,
                            s=>GutterHeight(arm,true,s),s=>GutterHeight(nextArm,false,s)):p.Z;
                        return new V3(xy.X,xy.Y,z);
                    }).ToList();
                    if(first==null)cut.Reverse();
                    mesh.Component=kind+" rounded end "+(index+1);
                    var contact=RoundedBandEnd(mesh,owner,fromFirst,source,fromFirst?lw:rw,cut,j.Center,curbAlongBoundary);
                    if(kind==ComponentType.Sidewalk && pendingCurbs.Remove(fromFirst,out var curb)){
                        CurbAlongSidewalk(curb.Mesh,curb.Component,owner,fromFirst,contact,j.Center);
                        if(gutterReturn is {} gutter)
                            pavementEdge=FitGutterToCurb(gutter.Mesh,gutter.Samples,curb.Mesh,curb.Component.ElevationOffset,fromFirst)
                                .Select(p=>p+new V3(j.Center.X,j.Center.Y,0)).ToList();
                        returns.Add(curb.Mesh);
                    }
                    returns.Add(mesh);j.DesignNotes.Add($"Return {index+1}: {kind} ends on the rounded return.");
                    continue;
                }
                var samples=new List<(V3 Near,V3 Far,double Width,double Depth)>();
                for(int k=0;k<path.Count;k++)
                {
                    var p=path[k];double t=p.Blend;
                    // Ease width, depth and height changes into each tangent.
                    t=t*t*(3-2*t);double offset=Mix(lw,rw,t);

                    double Inner(Arm owner,bool isLeft,SectionComponent? c,double station,double priorRise){
                        if(c==null)return owner.Road.Profile.ElevationAt(station)+
                            Site.Heights(owner.Road,owner.Sign>0?isLeft:!isLeft,(isLeft?owner.Left:owner.Right).Pavement[^1],station).outer+priorRise;
                        return owner.Road.Profile.ElevationAt(station)+Site.Heights(owner.Road,owner.Sign>0?isLeft:!isLeft,c,station).inner;
                    }
                    double z=GradeRail(path,k,arm,nextArm,s=>Inner(arm,true,first,s,lh),s=>Inner(nextArm,false,last,s,rh));
                    double width=Mix(first?.Width??0,last?.Width??0,t);
                    double far=GradeRail(path,k,arm,nextArm,
                        s=>Inner(arm,true,first,s,lh)+(first?.Width??0)*(first?.SlopePercent??0)/100,
                        s=>Inner(nextArm,false,last,s,rh)+(last?.Width??0)*(last?.SlopePercent??0)/100);
                    if(width<=1e-7)far=z;
                    var nearXY=p.Point+p.Normal*offset-j.Center;var farXY=p.Point+p.Normal*(offset+width)-j.Center;
                    samples.Add((new(nearXY.X,nearXY.Y,z),new(farXY.X,farXY.Y,far),width,Mix(firstThickness,lastThickness,t)));
                }
                CloseStrip(mesh,samples);returns.Add(mesh);
                if(kind==ComponentType.Gutter)gutterReturn=(mesh,samples);
                if(kind==ComponentType.Curb&&first!=null&&last!=null&&fittings[index]!=null){
                    var origin=new V3(j.Center.X,j.Center.Y,0);
                    var back=samples.Select(s=>s.Far+origin).ToList();
                    continuousCurbBacks.Add(first,back);
                    continuousCurbBacks.Add(last,back.AsEnumerable().Reverse().ToList());
                }
            }
            return pavementEdge;
        }
    }
    static void CloseStrip(ComponentMesh mesh,List<(V3 Near,V3 Far,double Width,double Depth)> samples)
    {
        // Retain the single tip adjacent to a positive-width strip, omitting zero-area lead-ins.
        var active=samples.Where((s,k)=>s.Width>1e-7||(k>0&&samples[k-1].Width>1e-7)||(k+1<samples.Count&&samples[k+1].Width>1e-7)).ToList();
        var top=new List<V3>();var depths=new List<double>();var pairs=new List<(int Near,int Far)>();
        int Vertex(V3 p,double depth){int found=top.FindIndex(v=>(v-p).Length<1e-8);if(found>=0)return found;top.Add(p);depths.Add(depth);return top.Count-1;}
        foreach(var s in active)pairs.Add((Vertex(s.Near,s.Depth),Vertex(s.Far,s.Depth)));
        mesh.PatchTopVertexCount=top.Count;mesh.Vertices.AddRange(top);mesh.Vertices.AddRange(top.Select((p,k)=>p-new V3(0,0,depths[k])));
        var boundary=pairs.Select(p=>p.Near).Concat(pairs.AsEnumerable().Reverse().Select(p=>p.Far));
        foreach(int v in boundary)if(mesh.PatchBoundary.Count==0||mesh.PatchBoundary[^1]!=v)mesh.PatchBoundary.Add(v);
        if(mesh.PatchBoundary[0]==mesh.PatchBoundary[^1])mesh.PatchBoundary.RemoveAt(mesh.PatchBoundary.Count-1);
        int count=top.Count;
        void Face(int x,int y,int z){if(x==y||y==z||z==x)return;double area=(top[y]-top[x]).Cross(top[z]-top[x]).Length/2;if(area<1e-12)return;mesh.Faces.Add((x,y,z));mesh.Faces.Add((count+x,count+z,count+y));mesh.SurfaceArea+=area;}
        for(int k=1;k<pairs.Count;k++){var prev=pairs[k-1];var next=pairs[k];Face(prev.Near,next.Far,prev.Far);Face(prev.Near,next.Near,next.Far);mesh.End+=((active[k].Near+active[k].Far)-(active[k-1].Near+active[k-1].Far)).Length/2;}
        for(int k=0;k<mesh.PatchBoundary.Count;k++){int x=mesh.PatchBoundary[k],y=mesh.PatchBoundary[(k+1)%mesh.PatchBoundary.Count];mesh.Faces.Add((x,count+x,count+y));mesh.Faces.Add((x,count+y,y));}

        Orient(mesh);
    }
    static Side Parse(List<SectionComponent> components)
    {
        int n=components.TakeWhile(c=>c.Type is ComponentType.TrafficLane or ComponentType.Shoulder).Count();
        if(n==0)n=components.TakeWhile(c=>c.Type==ComponentType.Sidewalk).Count();
        if(n==0||components.Take(n).Any(c=>Math.Abs(c.ElevationOffset)>1e-8))throw new ArgumentException("Intersections require traffic lanes/shoulders next to the centreline, without vertical pavement steps.");
        return new Side{Pavement=components.Take(n).ToList(),Bands=components.Skip(n).ToList()};



    }
    sealed record Fillet(double A,double B,V2 Center,double Sweep);
    static Fillet FitReturn(Arm a,Arm b,double radius)
    {
        V2 Center(Arm arm,double d,bool left)=>arm.Point(d,left)+arm.Normal(d,left)*radius;
        var ca=Center(a,0,true);var cb=Center(b,0,false);var ta=a.CenterDirection;var tb=b.CenterDirection;double det=ta.Cross(tb);
        double initialA=Math.Abs(det)>1e-8?(cb-ca).Cross(tb)/det:a.CutDistance/2,initialB=Math.Abs(det)>1e-8?(cb-ca).Cross(ta)/det:b.CutDistance/2;
        var seeds=new List<(double,double)>{(initialA,initialB)};
        foreach(double scale in new[]{0.5,1.5,2d})seeds.Add((initialA*scale,initialB*scale));
        foreach(double x in new[]{0.1,0.35,0.7})foreach(double y in new[]{0.1,0.35,0.7})seeds.Add((a.Available*x,b.Available*y));
        Fillet? best=null;
        foreach(var seed in seeds)
        {
            double x=Math.Clamp(seed.Item1,0,a.Available),y=Math.Clamp(seed.Item2,0,b.Available);
            for(int iteration=0;iteration<50;iteration++)
            {
                var c1=Center(a,x,true);var c2=Center(b,y,false);var f=c1-c2;
                if(f.Length<1e-7)
                {
                    var start=a.Point(x,true);var end=b.Point(y,false);double angle=Math.Atan2(start.Y-c1.Y,start.X-c1.X),finish=Math.Atan2(end.Y-c1.Y,end.X-c1.X);double sweep=-((angle-finish)%(2*Math.PI)+2*Math.PI)%(2*Math.PI);
                    if(x>0.01&&y>0.01&&sweep<-0.02&&sweep>-Math.PI+0.15&&(best==null||x+y<best.A+best.B))best=new(x,y,c1,sweep);
                    break;
                }
                double xa=Math.Max(0,x-0.001),xb=Math.Min(a.Available,x+0.001),ya=Math.Max(0,y-0.001),yb=Math.Min(b.Available,y+0.001);
                var da=(Center(a,xb,true)-Center(a,xa,true))*(1/(xb-xa));var db=(Center(b,yb,false)-Center(b,ya,false))*(-1/(yb-ya));double determinant=da.Cross(db);if(Math.Abs(determinant)<1e-9)break;
                double dx=-f.Cross(db)/determinant,dy=-da.Cross(f)/determinant;bool improved=false;
                for(double scale=1;scale>0.0001;scale*=0.5){double nx=x+dx*scale,ny=y+dy*scale;if(nx<0||nx>a.Available||ny<0||ny>b.Available)continue;if((Center(a,nx,true)-Center(b,ny,false)).Length<f.Length){x=nx;y=ny;improved=true;break;}}
                if(!improved)break;
            }
        }
        return best??throw new ArgumentException($"Cannot fit a tangent {radius:F2} m curb return between these approaches. Reduce the radius, extend the short approach, or trim the branch overrun.");
    }
    static List<EdgePoint> Return(Arm a,Arm b,double radius,Fillet? fit)
    {
        var result=new List<EdgePoint>();
        void Follow(Arm arm,bool left,double from,double to,double blendStart,double blendEnd)
        {
            int n=Math.Max(1,(int)Math.Ceiling(Math.Abs(to-from)/0.5));
            for(int i=0;i<=n;i++){double t=i/(double)n,d=from+(to-from)*t;var p=arm.Point(d,left);if(result.Count==0||(result[^1].Point-p).Length>1e-7)result.Add(new(p,arm.Normal(d,left),arm.Height(d,left),blendStart+(blendEnd-blendStart)*t));}
        }
        if(fit==null){Follow(a,true,a.CutDistance,0,0,0.5);Follow(b,false,0,b.CutDistance,0.5,1);return result;}
        Follow(a,true,a.CutDistance,fit.A,0,0);
        var start=a.Point(fit.A,true);double angle=Math.Atan2(start.Y-fit.Center.Y,start.X-fit.Center.X);int count=Math.Max(4,(int)Math.Ceiling(Math.Abs(fit.Sweep)/Math.Min(0.1,Math.Sqrt(0.08/radius))));
        for(int i=1;i<=count;i++){double t=i/(double)count,q=angle+fit.Sweep*t;var radial=new V2(Math.Cos(q),Math.Sin(q));var p=fit.Center+radial*radius;result.Add(new(p,radial*-1,a.EdgeZ(p,true)*(1-t)+b.EdgeZ(p,false)*t,t));}
        Follow(b,false,fit.B,b.CutDistance,1,1);return result;
    }
    public static Guid Id(Guid junction,string part)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(junction.ToString("N")+part)).AsSpan(0,16));
    static void Orient(ComponentMesh mesh){double signed=mesh.Faces.Sum(f=>mesh.Vertices[f.A].Dot(mesh.Vertices[f.B].Cross(mesh.Vertices[f.C])));if(signed<0)for(int i=0;i<mesh.Faces.Count;i++){var f=mesh.Faces[i];mesh.Faces[i]=(f.A,f.C,f.B);}if(mesh.Volume<1e-8)throw new ArgumentException("Degenerate intersection component.");}
}
