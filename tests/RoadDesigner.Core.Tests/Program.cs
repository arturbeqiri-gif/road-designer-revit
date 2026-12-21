using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.VerticalProfile;
using RoadDesigner.Core.Junctions;

int failed=0,passed=0;
void Test(string name,Action test){try{test();Console.WriteLine("PASS "+name);passed++;}catch(Exception e){Console.WriteLine("FAIL "+name+": "+e.Message);failed++;}}
void Near(double a,double b,double eps=1e-7){if(Math.Abs(a-b)>eps)throw new Exception($"Expected {b}, got {a}");}
void Reject(Action a){try{a();}catch(ArgumentException){return;}throw new Exception("Expected rejection");}
RoadDefinition Road()=>new(){Alignment=new(){Segments=[new(){Start=new(0,0),End=new(200,0)}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=200,Elevation=12}]}};
Test("Local slopes and driveway",()=>{
    var r=Road();r.Section=TypicalSection.Preset("Urban Road");
    var side=r.Section.Right;Site.Insert(side,true);Site.Insert(side,false);Site.Insert(side,false,true);
    Near(side[1].Width,.5);Near(side[3].Width,.5);Near(side[^1].Width,.5);
    r.Controls.Add(new(){Station=30,Slope=-5,Smooth=false});
    r.Controls.Add(new(){Station=30,Driveway=true,Before=1,After=1});
    r.Validate();
    Near(Site.Heights(r,false,side[0],20).outer,-.035*side[0].Width);
    Near(Site.Heights(r,false,side[0],30).outer,-.05*side[0].Width);
    Near(Site.Heights(r,false,side[0],50).outer,-.02*side[0].Width);
    Near(Site.Heights(r,false,side[2],30).inner-Site.Heights(r,false,side[1],30).outer,.02);
    CorridorBuilder.Build(r);
});
Test("Split dash phase and closed paint solids",()=>{
    var r=Road();r.Markings.Add(new(){Start=10,End=22,Style=Pattern.Dashed,Phase=1});
    var paint=CorridorBuilder.Build(r).Where(m=>m.Type==ComponentType.Marking).ToList();
    Near(paint.Count,3);Near(paint[0].End,12);Near(paint[1].Start,15);
    Near(paint.Sum(m=>m.Volume),6*.12*.004);
    foreach(var m in paint){
        var edges=m.Faces.SelectMany(f=>new[]{(f.A,f.B),(f.B,f.C),(f.C,f.A)}).ToHashSet();
        if(edges.Any(e=>!edges.Contains((e.Item2,e.Item1))))throw new Exception("Open paint mesh");
    }
});
Test("Parking generates parallel, perpendicular and angled bays with closed paint and shifted roadside bands",()=>{
    var road=Road();Site.Insert(road.Section.Left,true);
    road.ParkingZones=[
        new(){Start=10,End=40,Left=true},
        new(){Start=50,End=83,Left=true,Layout=ParkingLayout.Perpendicular,ManeuverWidth=1.5},
        new(){Start=30,End=90,Layout=ParkingLayout.Angled,ReverseAngle=true}
    ];
    var saved=RoadJson.Clone(road);
    var meshes=CorridorBuilder.Build(saved);
    foreach(var zone in saved.ParkingZones)
    {
        int count=ParkingGeometry.StallCount(saved,zone);
        var bay=meshes.Single(m=>m.ComponentId==zone.Id&&m.Type==ComponentType.Parking);
        var paint=meshes.Where(m=>m.ComponentId==zone.Id&&m.Type==ComponentType.Marking).ToList();
        if(count<4||paint.Count!=count+3)throw new Exception("Incorrect stall count or missing markings");
        CheckSolid(bay);foreach(var stripe in paint)CheckSolid(stripe);
        double width=zone.Layout switch{
            ParkingLayout.Parallel=>zone.StallWidth,
            ParkingLayout.Perpendicular=>zone.StallLength+zone.ManeuverWidth,
            _=>zone.StallLength*Math.Sin(zone.Angle*Math.PI/180)
        };
        Near(bay.Vertices.Max(p=>Math.Abs(p.Y)),3.5+width);
    }
    var gutter=meshes.First(m=>m.Type==ComponentType.Gutter&&m.Start<=25&&m.End>=25);
    int row=gutter.RowStations.IndexOf(25);
    Near(gutter.Vertices[row*4].Y,6);
    var edge=meshes.Single(m=>m.ComponentId==saved.ParkingZones[0].Id&&m.Type==ComponentType.Parking);
    if(!edge.Vertices.Take(edge.PatchTopVertexCount).Any(p=>(p-gutter.Vertices[row*4]).Length<1e-8))
        throw new Exception("Parking and gutter do not share a surface edge");
    saved.JunctionCuts=[new(){JunctionId=Guid.NewGuid(),Start=30,End=45}];
    Reject(()=>CorridorBuilder.Build(saved));
});
Test("Angled parking follows a curved alignment and can omit the stall paint",()=>{
    var road=Road();
    road.Alignment.Segments=[new(){Start=new(70,0),End=new(0,70),Center=new(0,0),Sweep=Math.PI/2}];
    road.Profile.Points[^1].Station=road.Length;
    var zone=new ParkingZone{Start=10,End=70,Layout=ParkingLayout.Angled,Angle=45,Left=true,MarkStalls=false};
    road.ParkingZones.Add(zone);
    var parking=CorridorBuilder.Build(road).Where(m=>m.ComponentId==zone.Id).ToList();
    if(ParkingGeometry.StallCount(road,zone)<5||parking.Count!=1)throw new Exception("Unexpected curved parking output");
    var bay=parking.Single();
    CheckSolid(bay);
    Near(bay.Vertices.Min(p=>p.XY.Length),70-3.5-zone.StallLength*Math.Sin(Math.PI/4));
});
Test("Stall count computes the end station on curved parking frontages",()=>{
    var road=Road();
    road.Alignment.Segments=[new(){Start=new(55,0),End=new(0,55),Center=new(0,0),Sweep=Math.PI/2}];
    road.Profile.Points[^1].Station=road.Length;
    foreach(var layout in Enum.GetValues<ParkingLayout>()){
        var zone=new ParkingZone{Start=10,Left=true,Layout=layout,RequestedStalls=7};
        zone.End=ParkingGeometry.EndForStalls(road,zone,7);
        road.ParkingZones=[zone];
        var meshes=CorridorBuilder.Build(road);
        if(ParkingGeometry.StallCount(road,zone)!=7||meshes.Count(m=>m.Type==ComponentType.Marking)!=10)
            throw new Exception("The calculated end does not produce the requested stalls");
    }
});
Test("Parking crosses a junction on its uninterrupted side with full-width mitered roadside bands",()=>{
    var trunk=JunctionRoad(new(-80,0),new(80,0));
    Site.Insert(trunk.Section.Right,true);
    var branch=JunctionRoad(new(0,0),new(0,60));
    var junction=Connect(trunk,branch);junction.CurbRadius=3;junction.Setback=5;
    var zone=new ParkingZone{Start=58,End=104,Transition=5};
    trunk.ParkingZones=[zone];
    var plan=JunctionNetwork.Build([trunk,branch],[junction],[trunk.Id]);
    var main=plan.Roads.Single(r=>r.Id==trunk.Id);
    var cut=main.JunctionCuts.Single();
    if(!cut.OpenRightForParking||cut.OpenLeftForParking||zone.Start>=cut.Start||zone.End<=cut.End)
        throw new Exception("The junction did not expose its uninterrupted edge");
    var meshes=CorridorBuilder.Build(main);
    var returnBands=plan.Junctions.Single().Meshes.Where(m=>m.RequiresFloor).ToList();
    if(returnBands.Count!=3||!returnBands.All(m=>m.Vertices.All(p=>p.Y<0)))
        throw new Exception("The through-side gutter, curb and sidewalk were not built as native-floor candidates");
    foreach(var mesh in returnBands)CheckSolid(mesh);
    CheckSeams(plan);
    var gutter=meshes.Single(m=>m.Type==ComponentType.Gutter&&m.RowStations.Contains(60));
    int row=gutter.RowStations.IndexOf(60);
    var width=gutter.Vertices[row*4+1].XY-gutter.Vertices[row*4].XY;
    Near(Math.Abs(width.Dot(new V2(1,-.5).Unit.Left)),.5,1e-5);
    if(!gutter.RequiresFloor)throw new Exception("The tapered gutter is not a native-floor candidate");
    zone.Left=true;
    Reject(()=>JunctionNetwork.Build([trunk,branch],[junction],[trunk.Id]));
});
Test("Parking preserves the pavement outline of a curved junction",()=>{
    var trunk=JunctionRoad(new(50,0),new(0,50));
    trunk.Alignment.Segments=[new(){Start=new(50,0),End=new(0,50),Center=new(0,0),Sweep=Math.PI/2}];
    trunk.Profile.Points[^1].Station=trunk.Length;
    var (point,tangent)=trunk.Alignment.At(30);
    var branch=JunctionRoad(point,point+tangent.Left*32);
    var junction=Connect(trunk,branch);
    junction.Center=point;junction.CurbRadius=3;junction.Setback=5;
    var original=JunctionNetwork.Build([trunk,branch],[junction],[trunk.Id]).Junctions.Single().Meshes[0];
    trunk.ParkingZones=[new(){Start=15,End=45}];
    var network=JunctionNetwork.Build([trunk,branch],[junction],[trunk.Id]);
    var updated=network.Junctions.Single().Meshes[0];
    if(!original.Vertices.SequenceEqual(updated.Vertices)||!original.Faces.SequenceEqual(updated.Faces))
        throw new Exception("Parking changed the approved junction pavement");
    CheckSeams(network);
});
Test("Ground contact clips at terrain boundary and zero depth",()=>{
    var fit=new TerrainContact();
    TerrainTriangle road=new(new(0,0,0),new(4,0,0),new(0,4,0));
    fit.Add(road,[]);
    if(fit.NeedsCut||fit.Fill.Count!=0)throw new Exception("No terrain should give no work");
    fit.Add(road,[new(new(1,0,-1),new(5,0,3),new(1,4,-1))]);
    if(!fit.NeedsCut||fit.Fill.Count!=1)throw new Exception("Expected mixed cut and fill");
    foreach(var (bottom,top) in fit.Fill.Single()){
        if(top.X<1||top.X>2||top.X+top.Y>4||bottom.Z>top.Z)throw new Exception("Fill outside footprint");
        Near(top.Z,0);Near(bottom.Z,top.X-2);
    }
});
Test("Straight station and tangent",()=>{var r=Road();Near(r.Length,200);Near(r.Alignment.At(50).Point.X,50);Near(r.Alignment.At(20).Tangent.X,1);});
Test("Circular arc and tangent",()=>{var a=new AlignmentSegment{Start=new(10,0),End=new(0,10),Center=new(0,0),Sweep=Math.PI/2};Near(a.Length,5*Math.PI);Near(a.At(a.Length/2).Point.X,Math.Sqrt(50));Near(a.At(a.Length).Tangent.X,-1);});
Test("Left and right offsets",()=>{var r=Road();Near(r.Alignment.Offset(10,3).Y,3);Near(r.Alignment.Offset(10,-3).Y,-3);});
Test("Ordering reversed curves",()=>{var a=HorizontalAlignment.Order([new(){Start=new(20,0),End=new(10,0)},new(){Start=new(0,0),End=new(10,0)}]);Near(a.Length,20);a.Reverse();Near(a.At(0).Point.X,0);});
Test("Disconnected geometry rejected",()=>Reject(()=>HorizontalAlignment.Order([new(){Start=new(0,0),End=new(10,0)},new(){Start=new(20,0),End=new(30,0)}])));
Test("Duplicate geometry rejected",()=>Reject(()=>HorizontalAlignment.Order([new(){Start=new(0,0),End=new(10,0)},new(){Start=new(0,0),End=new(10,0)}])));
Test("Sharp corner rejected",()=>Reject(()=>HorizontalAlignment.Order([new(){Start=new(0,0),End=new(10,0)},new(){Start=new(10,0),End=new(10,10)}])));
Test("Metric station formatting",()=>{if(Metric.Station(1020)!="1+020"||Metric.Station(20)!="0+020")throw new Exception("Format");});
Test("Unit conversions",()=>Near(Metric.ToMetres(Metric.ToFeet(12345.678)),12345.678));
Test("Vertical gradient",()=>{var r=Road();Near(r.Profile.Grade(0),0.01);Near(r.Profile.ElevationAt(100),11);});
Test("Parabolic vertical curve tangency",()=>{var p=new DesignProfile{Points=[new(){Station=0},new(){Station=50,Elevation=5,CurveLength=20},new(){Station=100}]};p.Validate(100);Near(p.ElevationAt(40),4);Near(p.ElevationAt(50),4.5);Near(p.ElevationAt(60),4);Near((p.ElevationAt(40.001)-p.ElevationAt(40))/0.001,0.1,1e-5);});
Test("Overlapping vertical curves rejected",()=>Reject(()=>new DesignProfile{Points=[new(){Station=0},new(){Station=30,CurveLength=50},new(){Station=60,CurveLength=50},new(){Station=100}]}.Validate(100)));
Test("Section slopes and thickness",()=>{var r=Road();var m=CorridorBuilder.Build(r,combineCarriageway:false)[0];Near(m.Vertices[1].Z-m.Vertices[0].Z,-0.07);Near(m.Vertices[1].Z-m.Vertices[2].Z,0.15);});
Test("Closed mesh edge manifold",()=>{foreach(var m in CorridorBuilder.Build(Road())){var edges=new Dictionary<(int,int),int>();foreach(var f in m.Faces)foreach(var e in new[]{(f.A,f.B),(f.B,f.C),(f.C,f.A)}){var k=(Math.Min(e.Item1,e.Item2),Math.Max(e.Item1,e.Item2));edges[k]=edges.GetValueOrDefault(k)+1;}if(edges.Values.Any(v=>v!=2))throw new Exception("Open edge");}});
Test("Exact straight slab volume",()=>{var r=Road();r.Section=new(){Left=[new(){Width=3,Thickness=0.2,SlopePercent=0}]};Near(CorridorBuilder.Build(r).Sum(m=>m.Volume),120,1e-6);});
Test("Chunks share identical boundary coordinates",()=>{var meshes=CorridorBuilder.Build(Road()).Where(m=>m.Component=="Carriageway").ToList();if(meshes.Count<2)throw new Exception("No joined chunks");for(int i=1;i<meshes.Count;i++)if(!meshes[i-1].SectionVertices(true).SequenceEqual(meshes[i].SectionVertices(false)))throw new Exception("Gap");});
Test("Terrain barycentric interpolation",()=>{var t=new TerrainSurface([new(new(0,0,0),new(100,0,10),new(0,100,20))]);Near(t.Elevation(new(10,20)),5);Reject(()=>t.Elevation(new(101,101)));});
Test("Cut and fill daylight",()=>{var t=new TerrainSurface([new(new(-100,-100,0),new(100,-100,0),new(0,100,0))]);var fill=t.Daylight(new(0,0,2),new(1,0),2,2,20);Near(fill.Point.X,4);if(fill.Cut)throw new Exception("Cut flag");var cut=t.Daylight(new(0,0,-2),new(1,0),2,2,20);Near(cut.Point.X,4);if(!cut.Cut)throw new Exception("Cut flag");});
Test("Definition JSON round trip",()=>{var r=Road();var c=RoadJson.Clone(r);c.Validate();Near(c.Length,200);Near(c.Origin.X,0);if(c.Id!=r.Id)throw new Exception("Identity lost");});
Test("Preserve exact slope station next to a sampling or chunk boundary",()=>{
    var r=Road();
    r.Controls.Add(new(){Station=50.002,Left=true,Slope=-5});
    var stations=CorridorBuilder.Stations(r);
    if(!stations.Contains(50.002)||stations.Contains(50)||stations.Zip(stations.Skip(1),(a,b)=>b-a).Min()<.01)
        throw new Exception("Redundant samples have formed a sliver");
    foreach(var mesh in CorridorBuilder.Build(r)){
        Near(mesh.RowStations[0],mesh.Start);Near(mesh.RowStations[^1],mesh.End);
        CheckSolid(mesh);
    }
});
Test("Adaptive arc sampling",()=>{var r=Road();r.Alignment.Segments=[new(){Start=new(100,0),End=new(0,100),Center=new(0,0),Sweep=Math.PI/2}];r.Profile.Points[^1].Station=r.Length;var s=CorridorBuilder.Stations(r);if(s.Zip(s.Skip(1),(a,b)=>b-a).Max()>2.001)throw new Exception("Arc sampling too coarse");CorridorBuilder.Build(r);});
Test("Invalid numeric input",()=>{var r=Road();r.Section.Left[0].Width=double.NaN;Reject(()=>r.Validate());});
Test("Picked polyline creates tangent fillet",()=>{var a=AlignmentDrawing.FromPoints([new(0,0),new(80,0),new(80,80)],20);Near(a.Segments.Count,3);Near(a.Segments[0].End.X,60);Near(a.Segments[1].Radius,20);a.Validate();});
Test("Picked right turn",()=>{var a=AlignmentDrawing.FromPoints([new(0,0),new(80,0),new(80,-80)],20);Near(a.Segments[1].Sweep,-Math.PI/2);a.Validate();});
Test("Too large fillet rejected",()=>Reject(()=>AlignmentDrawing.FromPoints([new(0,0),new(10,0),new(10,10)],20)));
Test("Drawing straight without radius",()=>Near(AlignmentDrawing.FromPoints([new(0,0),new(100,0)],0).Length,100));
Test("Three point arc",()=>{var a=AlignmentDrawing.ArcThrough(new(10,0),new(Math.Sqrt(50),Math.Sqrt(50)),new(0,10));Near(a.Radius,10);Near(a.Sweep,Math.PI/2);});
Test("Native floors are the default and explicit solid output survives reload",()=>{
    var r=Road();
    if(r.GeometryMode!=GeometryMode.EditableFloors)throw new Exception("Unexpected default");
    r.GeometryMode=GeometryMode.DirectShape;
    if(RoadJson.Clone(r).GeometryMode!=GeometryMode.DirectShape)throw new Exception("Explicit mode lost");
});
Test("Output and protection persistence",()=>{var r=Road();r.GeometryMode=GeometryMode.EditableFloors;r.PreservedComponentIds.Add(r.Section.Left[0].Id);var copy=RoadJson.Clone(r);if(copy.GeometryMode!=GeometryMode.EditableFloors||copy.PreservedComponentIds[0]!=r.Section.Left[0].Id)throw new Exception("Protection lost");});
RoadDefinition JunctionRoad(V2 from,V2 to)=>new(){TerrainUniqueId="terrain",Alignment=new(){Segments=[new(){Start=from,End=to}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(to-from).Length,Elevation=10}]}};
JunctionDefinition Connect(RoadDefinition a,RoadDefinition b)=>new(){RoadAId=a.Id,RoadBId=b.Id,Center=new(0,0)};
Test("Gutters and planted strips continue around sloped junction seams",()=>{
    var a=JunctionRoad(new(-56.845,0),new(70,0));var b=JunctionRoad(new(0,37.929),new(0,0));
    foreach(var side in new[]{a.Section.Left,a.Section.Right,b.Section.Left,b.Section.Right}){
        Site.Insert(side,true);Site.Insert(side,false);
    }
    a.Controls.Add(new(){Station=45,Left=true,Slope=-5});
    var j=Connect(a,b);j.CurbRadius=3;j.Setback=3;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);
    var patches=network.Junctions.Single().Meshes;
    foreach(var m in patches)CheckSolid(m);
    if(patches.Count(m=>m.Type==ComponentType.GreenStrip)!=3||patches.Count(m=>m.Type==ComponentType.Gutter)!=3)throw new Exception("Lost bands");
    CheckSeams(network);
});
Test("Different band layouts meet pedestrian and urban approaches",()=>{
    foreach(bool pedestrian in new[]{true,false})
    {
        var a=JunctionRoad(new(-80,0),new(90,0));var b=JunctionRoad(new(0,45),new(0,0));
        if(pedestrian)b.Section=TypicalSection.Preset("Pedestrian Road");
        foreach(var side in new[]{a.Section.Left,a.Section.Right}){Site.Insert(side,true);Site.Insert(side,false,true);}
        var j=Connect(a,b);j.CurbRadius=3;j.Setback=3;
        var network=JunctionNetwork.Build([a,b],[j],[a.Id]);
        foreach(var m in network.Junctions.Single().Meshes)CheckSolid(m);
        CheckSeams(network);
    }
});
Test("T intersection pavement and return solids",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var p=JunctionBuilder.Build(Connect(a,b),a,b);if(p.ArmCount!=3||p.Kind!="T branch"||p.Meshes.Count!=7)throw new Exception("Invalid T topology");Near(p.Cuts[a.Id].Start,75);Near(p.Cuts[a.Id].End,125);Near(p.Cuts[b.Id].Start,0);Near(p.Cuts[b.Id].End,25);});
Test("X crossing has four arms",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,-100),new(0,100));var p=JunctionBuilder.Build(Connect(a,b),a,b);if(p.ArmCount!=4||p.Meshes.Count!=9)throw new Exception("Invalid X topology");});
Test("Y branch at 60 degrees",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(50,86.6025403784));var p=JunctionBuilder.Build(Connect(a,b),a,b);if(p.Kind!="Y branch")throw new Exception("Not Y");});
Test("Intersection meshes are closed manifolds",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,-100),new(0,100));foreach(var mesh in JunctionBuilder.Build(Connect(a,b),a,b).Meshes){var edges=new Dictionary<(int,int),int>();foreach(var f in mesh.Faces)foreach(var e in new[]{(f.A,f.B),(f.B,f.C),(f.C,f.A)}){var key=(Math.Min(e.Item1,e.Item2),Math.Max(e.Item1,e.Item2));edges[key]=edges.GetValueOrDefault(key)+1;}if(edges.Values.Any(n=>n!=2)||mesh.Volume<=0)throw new Exception("Open or empty junction mesh");}});
Test("Trimmed corridors contain no crossing slabs",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var plan=JunctionNetwork.Build([a,b],[Connect(a,b)],[a.Id]);foreach(var road in plan.Roads)foreach(var mesh in CorridorBuilder.Build(road))foreach(var cut in road.JunctionCuts)if(mesh.End>cut.Start+1e-6&&mesh.Start<cut.End-1e-6)throw new Exception("Road still passes through junction");});
Test("Grade separated crossing rejected",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,-100),new(0,100));foreach(var point in b.Profile.Points)point.Elevation=15;Reject(()=>JunctionBuilder.Build(Connect(a,b),a,b));});
Test("Branch elevation matches trunk",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));b.Profile.Points[0].Elevation=12;JunctionBuilder.Build(Connect(a,b),a,b);Near(b.Profile.Points[0].Elevation,10);});
Test("Insufficient manual setback rejected",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var j=Connect(a,b);j.Setback=5;j.AutoFitApproaches=false;Reject(()=>JunctionBuilder.Build(j,a,b));});
Test("World origin offsets respected",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));a.Origin=new(500000,4000000,0);b.Origin=a.Origin;var j=Connect(a,b);j.Center=a.Origin.XY;var p=JunctionBuilder.Build(j,a,b);Near(p.Definition.Center.X,500000);if(p.Meshes.SelectMany(m=>m.Vertices).Any(v=>Math.Abs(v.X)>30||Math.Abs(v.Y)>30))throw new Exception("Geometry was not localised");});
Test("Junction definitions round trip",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var j=Connect(a,b);var copy=RoadJson.Clone(j);if(copy.Id!=j.Id||copy.RoadAId!=a.Id)throw new Exception("Junction identity lost");});
Test("Every road/junction seam vertex coincides in 3D",()=>
{
    var a=JunctionRoad(new(-100,0),new(100,0));a.Profile.Points[^1].Elevation=11;var b=JunctionRoad(new(0,100),new(0,0));b.Profile.Points[0].Elevation=12;
    var network=JunctionNetwork.Build([a,b],[Connect(a,b)],[a.Id]);var j=network.Junctions.Single();var joint=j.Meshes.SelectMany(m=>m.Vertices).ToArray();
    foreach(var road in network.Roads)foreach(var mesh in CorridorBuilder.Build(road))
    {
        var cut=road.JunctionCuts.Single();IEnumerable<V3> vertices=[];
        if(Math.Abs(mesh.Start-cut.End)<1e-7)vertices=vertices.Concat(mesh.SectionVertices(false));if(Math.Abs(mesh.End-cut.Start)<1e-7)vertices=vertices.Concat(mesh.SectionVertices(true));
        foreach(var p in vertices){var local=p+new V3(road.Origin.X-j.Definition.Center.X,road.Origin.Y-j.Definition.Center.Y,0);if(!joint.Any(q=>(q-local).Length<1e-7))throw new Exception($"Seam mismatch for {mesh.Component}: {local}");}
    }
});
Test("Road with two junctions regenerates as one network",()=>{var a=JunctionRoad(new(0,0),new(400,0));var b=JunctionRoad(new(100,0),new(100,100));var c=JunctionRoad(new(300,0),new(300,100));var j1=Connect(a,b);j1.Center=new(100,0);var j2=Connect(a,c);j2.Center=new(300,0);var network=JunctionNetwork.Build([a,b,c],[j1,j2],[b.Id]);if(network.Roads.Count!=3||network.Junctions.Count!=2||network.Roads.Single(r=>r.Id==a.Id).JunctionCuts.Count!=2)throw new Exception("Network propagation failed");});
foreach(var (distance,expectedGap) in new[]{(14.5,.1),(9.15,0d)})
Test($"Nearby junctions {distance} m apart fit facing approaches",()=>{
    var trunk=JunctionRoad(new(-50,0),new(60,0));
    var first=JunctionRoad(new(0,0),new(0,60));
    var second=JunctionRoad(new(distance,0),new(distance,60));
    foreach(var road in new[]{trunk,first,second})
    foreach(var side in new[]{road.Section.Left,road.Section.Right})
        side.RemoveAll(c=>c.Type==ComponentType.Sidewalk);
    trunk.Profile.Points[^1].Elevation=10.6;
    var a=Connect(trunk,first);a.Name="First";a.CurbRadius=1;a.Setback=3;
    var b=Connect(trunk,second);b.Name="Second";b.Center=new(distance,0);b.CurbRadius=1;b.Setback=3;
    var network=JunctionNetwork.Build([trunk,first,second],[b,a],[trunk.Id]);
    var roadCuts=network.Roads.Single(r=>r.Id==trunk.Id).JunctionCuts.OrderBy(c=>c.Start).ToArray();
    Near(roadCuts[1].Start-roadCuts[0].End,expectedGap);
    var previous=network.Junctions.Single(p=>p.Definition.Id==a.Id);
    var next=network.Junctions.Single(p=>p.Definition.Id==b.Id);
    if(!network.Junctions.All(p=>p.Definition.CurbRadius==1&&p.Definition.Setback==3))
        throw new Exception("Fitted approaches changed the saved design settings");
    foreach(var mesh in network.Junctions.SelectMany(p=>p.Meshes))CheckSolid(mesh);
    if(expectedGap==0){
        var left=previous.Meshes.SelectMany(m=>m.Vertices).Where(p=>Math.Abs(p.X+previous.Definition.Center.X-(roadCuts[0].End-50))<1e-7).ToList();
        var right=next.Meshes.SelectMany(m=>m.Vertices).Where(p=>Math.Abs(p.X+next.Definition.Center.X-(roadCuts[1].Start-50))<1e-7)
            .Select(p=>p+new V3(distance,0,0)).ToList();
        if(left.Count<6||left.Any(p=>!right.Any(q=>(p-q).Length<1e-7))||right.Any(p=>!left.Any(q=>(p-q).Length<1e-7)))
            throw new Exception("The common junction section has a seam gap");
    }
});
Test("Duplicate overlapping junction zones rejected",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));Reject(()=>JunctionNetwork.Build([a,b],[Connect(a,b),Connect(a,b)],[a.Id]));});
Test("Different legacy terrain links permit intersections",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));b.TerrainUniqueId="another terrain";JunctionBuilder.Build(Connect(a,b),a,b);});
Test("Road arc intersections are analytic",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));b.Alignment.Segments=[new(){Start=new(50,0),End=new(0,50),Center=new(0,0),Sweep=Math.PI/2}];b.Profile.Points[^1].Station=b.Length;var hits=JunctionFinder.Find(a,b);if(!hits.Any(h=>Math.Abs(h.Center.X-50)<1e-7))throw new Exception("Arc endpoint crossing missed");});
Test("Curved junction approach supported",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));b.Alignment.Segments=[new(){Start=new(0,0),End=new(100,100),Center=new(100,0),Sweep=-Math.PI/2}];b.Profile.Points[^1].Station=b.Length;var plan=JunctionBuilder.Build(Connect(a,b),a,b);if(plan.ArmCount!=3||plan.Meshes.Count!=7)throw new Exception("Curved branch not built");});
Test("Setback auto-fits the return radius",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var j=Connect(a,b);j.Setback=3;var plan=JunctionBuilder.Build(j,a,b);if(plan.EffectiveSetback<=9.5||plan.Definition.DesignNotes.Count==0)throw new Exception("Automatic fit did not enlarge the approach");});
Test("Curved trunk and short branch overrun",()=>{var a=JunctionRoad(new(0,0),new(40,0));a.Alignment.Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}];a.Profile.Points[^1].Station=a.Length;var hit=a.Alignment.At(25.102).Point;var direction=new V2(1,1).Unit;var b=JunctionRoad(hit-direction*11.552,hit+direction*60);var j=Connect(a,b);j.Center=hit;j.Setback=3;var plan=JunctionBuilder.Build(j,a,b);if(plan.ArmCount!=3||plan.Cuts[b.Id].Start!=0)throw new Exception("Short overrun was not treated as T");});
Test("Default distances remain valid on curved trunk",()=>{var a=JunctionRoad(new(0,0),new(40,0));a.Alignment.Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}];a.Profile.Points[^1].Station=a.Length;var hit=a.Alignment.At(25.102).Point;var direction=new V2(1,1).Unit;var b=JunctionRoad(hit-direction*11.552,hit+direction*60);var j=Connect(a,b);j.Center=hit;JunctionBuilder.Build(j,a,b);});
Test("Curved junction meshes and road seams remain watertight",()=>
{
    var a=JunctionRoad(new(0,0),new(40,0));a.Alignment.Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}];a.Profile.Points[^1].Station=a.Length;a.Profile.Points[^1].Elevation=10.3;var hit=a.Alignment.At(25.102).Point;var d=new V2(1,1).Unit;var b=JunctionRoad(hit-d*11.552,hit+d*60);var definition=Connect(a,b);definition.Center=hit;definition.Setback=3;var network=JunctionNetwork.Build([a,b],[definition],[a.Id]);var junction=network.Junctions.Single();
    foreach(var mesh in junction.Meshes){var edges=new Dictionary<(int,int),int>();foreach(var f in mesh.Faces)foreach(var e in new[]{(f.A,f.B),(f.B,f.C),(f.C,f.A)}){var key=(Math.Min(e.Item1,e.Item2),Math.Max(e.Item1,e.Item2));edges[key]=edges.GetValueOrDefault(key)+1;}if(edges.Values.Any(n=>n!=2))throw new Exception("Curved junction has open edges");}
    var vertices=junction.Meshes.SelectMany(m=>m.Vertices).ToArray();foreach(var road in network.Roads)foreach(var mesh in CorridorBuilder.Build(road))
    {var cut=road.JunctionCuts.Single();IEnumerable<V3> seam=[];if(Math.Abs(mesh.End-cut.Start)<1e-7)seam=seam.Concat(mesh.SectionVertices(true));if(Math.Abs(mesh.Start-cut.End)<1e-7)seam=seam.Concat(mesh.SectionVertices(false));foreach(var p in seam){var local=p+new V3(road.Origin.X-junction.Definition.Center.X,road.Origin.Y-junction.Definition.Center.Y,0);if(!vertices.Any(q=>(q-local).Length<1e-6))throw new Exception("Curved seam mismatch: "+mesh.Component);}}
});
Test("Concave polygon triangulation retains collinear boundary vertices",()=>{V2[] polygon=[new(0,0),new(2,0),new(4,0),new(4,4),new(2,2),new(0,4)];var triangles=PolygonTriangulator.Triangulate(polygon);double area=triangles.Sum(t=>(polygon[t.B]-polygon[t.A]).Cross(polygon[t.C]-polygon[t.A])/2);Near(area,12);if(triangles.SelectMany(t=>new[]{t.A,t.B,t.C}).Distinct().Count()!=polygon.Length)throw new Exception("Boundary breakpoint dropped");});
Test("Plan outline omits sampling cross-edges and diagonals",()=>{var r=Road();var mesh=CorridorBuilder.Build(r)[0];var outline=PlanOutline.FromMesh(mesh);if(outline.Count!=mesh.PatchBoundary.Count)throw new Exception("Unexpected outline edge count");foreach(var edge in outline)if(Math.Abs(edge.Start.X-edge.End.X)<1e-7&&edge.Start.X>mesh.Start+1e-7&&edge.Start.X<mesh.End-1e-7)throw new Exception("Internal station line in plan");});
Test("Junction plan contains outer boundary, no centre rays",()=>{var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));var patch=JunctionBuilder.Build(Connect(a,b),a,b).Meshes[0];var outline=PlanOutline.FromMesh(patch);if(outline.Count!=patch.PatchBoundary.Count||outline.Any(e=>e.Start.Length<1e-7||e.End.Length<1e-7))throw new Exception("Internal junction rays remain");});
void CheckSolid(ComponentMesh mesh)
{
    if(!double.IsFinite(mesh.Volume)||mesh.Volume<1e-8)throw new Exception("Invalid volume");
    var edges=new Dictionary<(int,int),(int Count,int Direction)>();
    foreach(var f in mesh.Faces)
    {
        if((mesh.Vertices[f.B]-mesh.Vertices[f.A]).Cross(mesh.Vertices[f.C]-mesh.Vertices[f.A]).Length<1e-10)throw new Exception("Degenerate face in "+mesh.Component);
        foreach(var e in new[]{(f.A,f.B),(f.B,f.C),(f.C,f.A)}){var key=(Math.Min(e.Item1,e.Item2),Math.Max(e.Item1,e.Item2));var old=edges.GetValueOrDefault(key);edges[key]=(old.Count+1,old.Direction+(e.Item1<e.Item2?1:-1));}
    }
    if(edges.Values.Any(e=>e.Count!=2||e.Direction!=0))throw new Exception("Open or inconsistently oriented mesh: "+mesh.Component);
}
void CheckSeams(JunctionNetworkPlan network)
{
    var junction=network.Junctions.Single();var points=junction.Meshes.SelectMany(m=>m.Vertices).ToArray();
    foreach(var road in network.Roads)foreach(var mesh in CorridorBuilder.Build(road))
    {
        var cut=road.JunctionCuts.Single();IEnumerable<V3> seam=[];if(Math.Abs(mesh.Start-cut.End)<1e-7)seam=seam.Concat(mesh.SectionVertices(false));if(Math.Abs(mesh.End-cut.Start)<1e-7)seam=seam.Concat(mesh.SectionVertices(true));
        foreach(var p in seam){var local=p+new V3(road.Origin.X-junction.Definition.Center.X,road.Origin.Y-junction.Definition.Center.Y,0);if(!points.Any(q=>(q-local).Length<1e-7))throw new Exception("Mixed-section seam mismatch: "+mesh.Component);}
    }
}
foreach(string main in new[]{"Urban Road","Rural Road","Pedestrian Road"})foreach(string branch in new[]{"Urban Road","Rural Road","Pedestrian Road"})
Test($"Mixed preset junction {main} / {branch}",()=>
{
    var a=JunctionRoad(new(-100,0),new(100,0));a.Section=TypicalSection.Preset(main);var b=JunctionRoad(new(0,0),new(0,100));b.Section=TypicalSection.Preset(branch);var j=Connect(a,b);j.CurbRadius=3;j.Setback=5;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);foreach(var mesh in network.Junctions.Single().Meshes)CheckSolid(mesh);CheckSeams(network);
    foreach(var mesh in network.Junctions.Single().Meshes)if(PlanOutline.FromMesh(mesh).Count!=mesh.PatchBoundary.Count)throw new Exception("Transition outline includes internal edges");
});
Test("Curved mixed widths and missing curb/trotuar",()=>
{
    var a=JunctionRoad(new(0,0),new(40,0));a.Alignment.Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}];a.Profile.Points[^1].Station=a.Length;var hit=a.Alignment.At(25.102).Point;var d=new V2(1,1).Unit;var b=JunctionRoad(hit-d*8,hit+d*60);b.Section=TypicalSection.Preset("Rural Road");var j=Connect(a,b);j.Center=hit;j.CurbRadius=3;j.Setback=5;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);foreach(var mesh in network.Junctions.Single().Meshes)CheckSolid(mesh);CheckSeams(network);if(!network.Junctions.Single().Definition.DesignNotes.Any(n=>n.Contains("rounded return")))throw new Exception("Transition not reported");
});
Test("Additional branches share one patch and preserve a separate junction",()=>{
    var trunk=JunctionRoad(new(-120,0),new(180,0));
    var north=JunctionRoad(new(0,0),new(0,100));
    var southwest=JunctionRoad(new(-50,-86.6),new(0,0));
    var southeast=JunctionRoad(new(0,0),new(50,-86.6));
    var neighbor=JunctionRoad(new(75,0),new(75,100));
    southwest.Profile.Points[^1].Elevation=10.4;
    var original=Connect(trunk,north);original.Setback=5;
    var separate=Connect(trunk,neighbor);separate.Center=new(75,0);separate.Setback=5;
    var second=JunctionNetwork.AttachBranch(Connect(trunk,southwest),[original,separate]);
    var third=JunctionNetwork.AttachBranch(Connect(north,southeast),[second,separate]);
    var saved=RoadJson.Read<JunctionDefinition>(RoadJson.Write(third));
    var plan=JunctionNetwork.Build([trunk,north,southwest,southeast,neighbor],[saved,separate],[southeast.Id]);
    var combined=plan.Junctions.Single(j=>j.Definition.Id==original.Id);
    if(saved.Version!=JunctionDefinition.MultiRoadVersion||combined.ArmCount!=5||combined.Cuts.Count!=4||plan.Junctions.Count!=2||
        combined.Meshes.Count(m=>m.Type==ComponentType.TrafficLane)!=1)
        throw new Exception("Branches were not combined into one junction");
    if(plan.Roads.Single(r=>r.Id==trunk.Id).JunctionCuts.Count!=2)
        throw new Exception("The separate junction lost its cut");
    Near(plan.Roads.Single(r=>r.Id==southwest.Id).Profile.Points[^1].Elevation,10);
    foreach(var mesh in combined.Meshes)CheckSolid(mesh);
    CheckSeams(new(){Roads=plan.Roads.Where(r=>combined.Cuts.ContainsKey(r.Id)).Select(r=>{
        var copy=RoadJson.Clone(r);copy.JunctionCuts.RemoveAll(c=>c.JunctionId!=original.Id);return copy;
    }).ToList(),Junctions=[combined]});
});
Test("Return thickness interpolates between different sidewalk sections",()=>
{
    var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));foreach(var c in b.Section.Left.Concat(b.Section.Right).Where(c=>c.Type==ComponentType.Sidewalk)){c.Thickness=0.22;c.Width=2;}
    var network=JunctionNetwork.Build([a,b],[Connect(a,b)],[a.Id]);foreach(var mesh in network.Junctions.Single().Meshes)CheckSolid(mesh);CheckSeams(network);if(network.Junctions.Single().Meshes.Count(m=>m.HasVariableThickness)!=2)throw new Exception("Varying-thickness return not identified");
});
Test("Unavailable terrain remains distinct from zero elevation",()=>
{
    var terrain=new TerrainSurface([new(new(0,0,0),new(10,0,0),new(0,10,0))]);if(!terrain.TryElevation(new(1,1),out double z)||z!=0||terrain.TryElevation(new(20,20),out _))throw new Exception("Terrain availability was lost");Reject(()=>terrain.Elevation(new(20,20)));
    var legacy=RoadJson.Read<GroundPoint>("{\"Station\":0,\"Elevation\":0}");if(!legacy.IsAvailable)throw new Exception("Legacy ground no longer available");var road=Road();road.Ground=[new(){Station=0,Elevation=10},new(){Station=50,IsAvailable=false}];var saved=RoadJson.Clone(road);if(saved.Ground[1].IsAvailable||!saved.Ground[0].IsAvailable)throw new Exception("Ground gap persistence failed");
});
Test("One carriageway body per interval spans both sides of the axis",()=>
{
    var road=Road();var joined=CorridorBuilder.Build(road).Where(m=>m.Type==ComponentType.TrafficLane).ToList();if(joined.Count!=4||joined.Any(m=>m.SourceComponentIds.Count!=2||m.Component!="Carriageway"))throw new Exception("Road remains split at its axis");
    foreach(var mesh in joined){CheckSolid(mesh);var top=mesh.SectionVertices(false).Take(3).ToArray();Near(top.Min(p=>p.Y),-3.5);Near(top.Max(p=>p.Y),3.5);Near(top[1].Z,road.Profile.ElevationAt(mesh.Start));}
});
Test("Unified slab retains independent left and right cross slopes",()=>
{
    var road=Road();road.Section.Left[0].SlopePercent=-3;road.Section.Right[0].SlopePercent=-1;var mesh=CorridorBuilder.Build(road)[0];var top=mesh.SectionVertices(false).Take(3).ToArray();Near(top[0].Z,9.965);Near(top[1].Z,10);Near(top[2].Z,9.895);Near(mesh.Volume,CorridorBuilder.Build(road,false).Where(m=>m.Type==ComponentType.TrafficLane&&m.Start==mesh.Start).Sum(m=>m.Volume),1e-6);
});
Test("Curved crowned slab preserves original top triangles and volume",()=>
{
    var road=Road();road.Alignment.Segments=[new(){Start=new(100,0),End=new(0,100),Center=new(0,0),Sweep=Math.PI/2}];road.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=road.Length/2,Elevation=12,CurveLength=30},new(){Station=road.Length,Elevation=11}];
    var raw=CorridorBuilder.Build(road,false).Where(m=>m.Type==ComponentType.TrafficLane).ToList();var joined=CorridorBuilder.Build(road).Where(m=>m.Type==ComponentType.TrafficLane).ToList();
    IEnumerable<string> TopTriangles(ComponentMesh m)=>m.Faces.Where(f=>m.PatchTopVertexCount>0?f.A<m.PatchTopVertexCount&&f.B<m.PatchTopVertexCount&&f.C<m.PatchTopVertexCount:f.A%4<2&&f.B%4<2&&f.C%4<2).Select(f=>string.Join(";",new[]{m.Vertices[f.A].ToString(),m.Vertices[f.B].ToString(),m.Vertices[f.C].ToString()}.OrderBy(p=>p,StringComparer.Ordinal)));
    if(!raw.SelectMany(TopTriangles).OrderBy(s=>s,StringComparer.Ordinal).SequenceEqual(joined.SelectMany(TopTriangles).OrderBy(s=>s,StringComparer.Ordinal)))throw new Exception("Combining changed the design triangulation");Near(raw.Sum(m=>m.Volume),joined.Sum(m=>m.Volume),1e-6);foreach(var m in joined)CheckSolid(m);
});
Test("Different lane material or thickness remains separate",()=>
{
    var road=Road();road.Section.Right[0].Material="Different asphalt";if(CorridorBuilder.Build(road).Any(m=>m.SourceComponentIds.Count>1))throw new Exception("Different materials were lost");road=Road();road.Section.Right[0].Thickness=0.2;if(CorridorBuilder.Build(road).Any(m=>m.SourceComponentIds.Count>1))throw new Exception("Different layer depths were lost");
});
Test("Old protected half is not joined into a replacement",()=>
{
    var road=Road();road.PreservedComponentIds.Add(road.Section.Right[0].Id);if(CorridorBuilder.Build(road).Any(m=>m.SourceComponentIds.Count>1))throw new Exception("Protected half would be overlapped");road.PreservedComponentIds.Clear();var id=CorridorBuilder.Build(road)[0].ComponentId;road.Section.Left[0].Width=4;Near(CorridorBuilder.Build(road)[0].ComponentId==id?1:0,1);road.PreservedComponentIds.Add(id);if(CorridorBuilder.Build(road).Where(m=>!road.PreservedComponentIds.Contains(m.ComponentId)).Any(m=>m.Type==ComponentType.TrafficLane))throw new Exception("Protected full slab would be replaced");
});
Test("Unified slab plan has no centerline wall or edge",()=>
{
    var mesh=CorridorBuilder.Build(Road())[0];if(mesh.Faces.Any(f=>new[]{mesh.Vertices[f.A],mesh.Vertices[f.B],mesh.Vertices[f.C]}.All(p=>Math.Abs(p.Y)<1e-8)))throw new Exception("Internal vertical center wall retained");if(PlanOutline.FromMesh(mesh).Any(e=>Math.Abs(e.Start.Y)<1e-8&&Math.Abs(e.End.Y)<1e-8))throw new Exception("Axis edge remains in plan");
});
Test("Missing branch sidewalk terminates at the back of the continuous curb",()=>
{
    var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,100));
    foreach(var side in new[]{a.Section.Left,a.Section.Right,b.Section.Left,b.Section.Right})Site.Insert(side,true);
    foreach(var side in new[]{b.Section.Left,b.Section.Right}){
        side.RemoveAll(c=>c.Type==ComponentType.Sidewalk);
        side.Single(c=>c.Type==ComponentType.Curb).Width=.25;
        side.Single(c=>c.Type==ComponentType.Gutter).Width=.35;
    }
    b.Profile.Points[^1].Elevation=12;
    var j=Connect(a,b);j.CurbRadius=3;j.Setback=5;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);var plan=network.Junctions.Single();CheckSeams(network);
    var caps=plan.Meshes.Where(m=>m.Type==ComponentType.Sidewalk && m.Vertices.All(p=>p.Y>0)).ToList();
    if(caps.Count!=2)throw new Exception("Expected one full-width cap on each side of the branch");
    foreach(var cap in caps){
        CheckSolid(cap);
        var top=cap.Vertices.Take(cap.PatchTopVertexCount).ToList();
        double side=Math.Sign(top[0].X);
        var curb=plan.Meshes.Single(m=>m.Type==ComponentType.Curb&&m.Vertices.All(p=>side*p.X>0&&p.Y>0));
        var back=curb.Vertices.Take(curb.PatchTopVertexCount).Where((_,i)=>i%2==1).ToList();
        if(back[0].Y>back[^1].Y)back.Reverse();
        Near(top.Min(p=>p.Y),4.15);Near(top.Max(p=>p.Y),5.65);
        var contact=back.TakeWhile(p=>p.Y<5.65-1e-7).ToList();
        int end=contact.Count;
        if(end<4||end==back.Count)throw new Exception("Missing curb back samples along the return");
        var last=back[end-1];var next=back[end];
        contact.Add(last+(next-last)*((5.65-last.Y)/(next.Y-last.Y)));
        int start=top.FindIndex(p=>(p-contact[0]).Length<1e-7);
        if(start<0||!new[]{1,-1}.Any(direction=>contact.Select((p,i)=>
            (p-top[(start+direction*i+top.Count)%top.Count]).Length<1e-7).All(matches=>matches)))
            throw new Exception("Sidewalk boundary does not follow the curb back in plan and elevation");
    }
    if(!plan.Definition.DesignNotes.Any(n=>n.Contains("rounded return")))throw new Exception("Contact behavior not reported");
});
Test("Curb follows the sidewalk cap with fixed width, rise and thickness",()=>{
    var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,70));
    foreach(var side in new[]{a.Section.Left,a.Section.Right})Site.Insert(side,true);
    b.Section=TypicalSection.Preset("Pedestrian Road");
    var j=Connect(a,b);j.CurbRadius=3;j.Setback=5;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);CheckSeams(network);
    var meshes=network.Junctions.Single().Meshes;
    var curbs=meshes.Where(m=>m.Type==ComponentType.Curb&&m.Component.Contains("rounded end")).ToList();
    if(curbs.Count!=2)throw new Exception("Missing sidewalk cap curbs");
    var walks=meshes.Where(m=>m.Type==ComponentType.Sidewalk).SelectMany(m=>m.Vertices.Take(m.PatchTopVertexCount)).ToList();
    var gutter=meshes.Where(m=>m.Type==ComponentType.Gutter).SelectMany(m=>m.Vertices.Take(m.PatchTopVertexCount)).ToList();
    int checkedRise=0;
    foreach(var mesh in curbs){
        CheckSolid(mesh);int n=mesh.PatchTopVertexCount;
        for(int i=0;i<n;i+=2){
            var front=mesh.Vertices[i];var back=mesh.Vertices[i+1];
            if(!walks.Any(p=>(p-back).Length<1e-7))throw new Exception("Curb detached from sidewalk cap");
            Near(front.Z,back.Z);
            Near((mesh.Vertices[n+i]-front).Length,.3);
            Near((mesh.Vertices[n+i+1]-back).Length,.3);
            if(i>0){
                var tangent=(back-mesh.Vertices[i-1]).XY.Unit;
                Near(Math.Abs((back-front).XY.Dot(tangent.Left)),.15);
            }
            var ground=gutter.Where(p=>(p.XY-front.XY).Length<1e-7).ToList();
            if(ground.Count==0)throw new Exception("Gutter edge does not meet the curb front");
            foreach(var p in ground){Near(front.Z-p.Z,.15);checkedRise++;}
        }
    }
    if(checkedRise<4)throw new Exception("Curb did not follow the gutter return");
    double OverlapArea(V2[] a,V2[] b){
        var polygon=a.ToList();
        for(int i=0;i<3&&polygon.Count>0;i++){
            var start=b[i];var direction=b[(i+1)%3]-start;
            var input=polygon;polygon=[];
            for(int k=0;k<input.Count;k++){
                var p=input[k];var q=input[(k+1)%input.Count];
                double dp=direction.Cross(p-start),dq=direction.Cross(q-start);
                if(dp>=0)polygon.Add(p);
                if((dp>0&&dq<0)||(dp<0&&dq>0))polygon.Add(p+(q-p)*(dp/(dp-dq)));
            }
        }
        if(polygon.Count<3)return 0;
        return Math.Abs(Enumerable.Range(0,polygon.Count).Sum(i=>polygon[i].Cross(polygon[(i+1)%polygon.Count])))/2;
    }
    IEnumerable<V2[]> TopTriangles(ComponentMesh mesh)=>mesh.Faces
        .Where(f=>f.A<mesh.PatchTopVertexCount&&f.B<mesh.PatchTopVertexCount&&f.C<mesh.PatchTopVertexCount)
        .Select(f=>new[]{mesh.Vertices[f.A].XY,mesh.Vertices[f.B].XY,mesh.Vertices[f.C].XY});
    foreach(var curb in curbs)
    foreach(var drain in meshes.Where(m=>m.Type==ComponentType.Gutter))
    foreach(var first in TopTriangles(curb))
    foreach(var second in TopTriangles(drain))
        if(OverlapArea(first,second)>1e-8)throw new Exception($"Gutter overlaps {curb.Component}/{drain.Component}: {OverlapArea(first,second):G5} {string.Join(" ",first)} / {string.Join(" ",second)}");
});
Test("Matching sidewalks ease between their full widths around a corner",()=>{
    var a=JunctionRoad(new(-80,0),new(80,0));var b=JunctionRoad(new(0,0),new(0,60));
    foreach(var c in b.Section.Left.Concat(b.Section.Right).Where(c=>c.Type==ComponentType.Sidewalk))c.Width=2.4;
    var settings=Connect(a,b);settings.CurbRadius=2;
    var plan=JunctionBuilder.Build(settings,a,b);
    var transitions=plan.Meshes.Where(m=>m.Type==ComponentType.Sidewalk).Select(m=>
        Enumerable.Range(0,m.PatchTopVertexCount/2).Select(i=>(m.Vertices[2*i].XY-m.Vertices[2*i+1].XY).Length).ToList())
        .Where(widths=>Math.Abs(widths[0]-widths[^1])>.5).ToList();
    if(transitions.Count!=2)throw new Exception("Missing width changes");
    foreach(var widths in transitions){
        if(widths[0]>widths[^1])widths.Reverse();
        Near(widths[0],1.5);Near(widths[^1],2.4);
        if(widths.Zip(widths.Skip(1),(x,y)=>y-x).Any(delta=>delta< -1e-8))throw new Exception("Width reverses");
    }
});
Test("Sidewalk outside elevation transitions before the radius with a matching approach grade",()=>{
    var a=JunctionRoad(new(-100,0),new(100,0));var b=JunctionRoad(new(0,0),new(0,80));
    a.Profile.Points[0].Elevation=8;a.Profile.Points[^1].Elevation=12;
    b.Profile.Points[0].Elevation=10;b.Profile.Points[^1].Elevation=14;
    var j=Connect(a,b);j.Setback=5;j.CurbRadius=3;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);CheckSeams(network);
    var plan=network.Junctions.Single();
    if(plan.EffectiveSetback<9.5)throw new Exception("No transition length ahead of radius");
    var m=plan.Meshes.First(m=>m.Type==ComponentType.Sidewalk&&m.Component.Contains("return")&&m.Vertices[1].Y>0&&m.Vertices[1].X>0);
    var p=m.Vertices[1]+new V3(plan.Definition.Center.X,plan.Definition.Center.Y,0);
    var q=m.Vertices[3]+new V3(plan.Definition.Center.X,plan.Definition.Center.Y,0);
    var h=JunctionFinder.Project(a,p.XY);var k=JunctionFinder.Project(a,q.XY);
    var road=network.Roads.Single(r=>r.Id==a.Id);
    bool left=(p.Y>0);var component=(left?road.Section.Left:road.Section.Right).Single(c=>c.Type==ComponentType.Sidewalk);
    double Original(double station)=>road.Profile.ElevationAt(station)+Site.Heights(road,left,component,station).outer;
    Near(p.Z,Original(h.Station));
    if(Math.Abs(q.Z-Original(k.Station))<1e-6)throw new Exception("Outside elevation is unchanged until the arc");
    Near((q.Z-p.Z)/(k.Station-h.Station),.02,.015);
    foreach(var mesh in plan.Meshes)CheckSolid(mesh);
});
Test("Geometry diagnostics format without recursive computed properties",()=>{if(new V2(1,2).ToString().Length>100||new V3(1,2,3).ToString().Length>100)throw new Exception("Invalid diagnostic text");});
Test("Curved sidewalk outside rail continues its original alignment offset",()=>
{
    var a=JunctionRoad(new(0,0),new(40,0));a.Alignment.Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}];a.Profile.Points[^1].Station=a.Length;var hit=a.Alignment.At(25.102).Point;var d=new V2(1,1).Unit;var b=JunctionRoad(hit-d*8,hit+d*60);b.Section=TypicalSection.Preset("Rural Road");var j=Connect(a,b);j.Center=hit;j.CurbRadius=3;j.Setback=5;var plan=JunctionBuilder.Build(j,a,b);
    var ends=plan.Meshes.Where(m=>m.Type==ComponentType.Sidewalk&&m.Component.Contains("rounded end")).ToList();
    if(ends.Count!=2)throw new Exception("Expected two sidewalk ends");
    foreach(var mesh in ends){
        CheckSolid(mesh);
        var offsets=mesh.Vertices.Take(mesh.PatchTopVertexCount).Select(p=>JunctionFinder.Project(a,p.XY+plan.Definition.Center).Distance).ToList();
        Near(offsets.Max(),5.15,1e-7);Near(offsets.Min(),3.65,1e-7);
        if(offsets.Any(d=>d>5.15+1e-7||d<3.65-1e-7))throw new Exception("Sidewalk leaves its original rails");
    }
});
Test("Cross-road references include trimmed geometry and world origins",()=>{
    var main=JunctionRoad(new(-50,0),new(50,0));main.Origin=new(100,200,0);
    var branch=JunctionRoad(new(0,-30),new(0,0));branch.Origin=main.Origin;
    main.Profile.Points[0].Elevation=5;main.Profile.Points[^1].Elevation=15;
    main.JunctionCuts.Add(new(){JunctionId=Guid.NewGuid(),Start=40,End=60});
    var section=RoadReferences.Crossings(branch,[main,branch]).Single();
    Near(section.Station,50);Near(section.AxisElevation,10);
    if(section.Points.Min(p=>p.X)>=30||section.Points.Max(p=>p.X)<=30)throw new Exception("Incomplete cross section at branch end");
    var longitudinal=RoadReferences.Longitudinals(branch,30,[main]).Single();
    Near(longitudinal.AxisElevation,10);
    if(longitudinal.Points.Max(p=>p.Y)-longitudinal.Points.Min(p=>p.Y)<.5)throw new Exception("Missing longitudinal grade");
    if(RoadReferences.Longitudinals(branch,0,[main]).Any())throw new Exception("Distant reference shown");
});
Test("Rounded pedestrian branch keeps the gutter continuous and avoids steep triangulation slivers",()=>{
    var a=RoadJson.Read<List<RoadDefinition>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","CurvedSteepJunction.json")))[0];
    var b=new RoadDefinition{Name="Pedestrian branch",Origin=new(56.4258638212181,11.7627175303695,0),
        Section=TypicalSection.Preset("Pedestrian Road"),
        Alignment=new(){Segments=[new(){Start=new(0,0),End=new(-24.090210326744085,-34.40438586013755)}]},
        Profile=new(){Points=[new(){Station=0,Elevation=-.9305820764800748},
            new(){Station=36.910989614690486,Elevation=4.323366370303789},
            new(){Station=42,Elevation=4.550684656900202}]}};
    var hit=JunctionFinder.Find(a,b).Single();
    var j=Connect(a,b);j.Center=hit.Center;j.Setback=5;j.CurbRadius=3;
    var network=JunctionNetwork.Build([a,b],[j],[a.Id]);CheckSeams(network);
    var plan=network.Junctions.Single();
    if(plan.MaximumSurfaceSlopePercent>16)throw new Exception("Triangulation introduces a steep sliver");
    if(plan.Meshes.Count(m=>m.Component.Contains("rounded end"))!=4||
        plan.Meshes.Count(m=>m.Type==ComponentType.Gutter)!=3)throw new Exception("Missing rounded ends or gutters");
    foreach(var mesh in plan.Meshes)CheckSolid(mesh);
});
Test("Curved junction with steep approach grades remains closed and reports its actual slope",()=>{
    var roads=RoadJson.Read<List<RoadDefinition>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","CurvedSteepJunction.json")));
    var a=roads[0];var b=roads[1];
    var hit=JunctionFinder.Find(a,b).Single();
    var j=Connect(a,b);j.Center=hit.Center;j.Setback=10;j.CurbRadius=3;
    var network=JunctionNetwork.Build(roads,[j],[a.Id,b.Id]);
    CheckSeams(network);
    foreach(var mesh in network.Junctions.Single().Meshes)CheckSolid(mesh);
    var plan=network.Junctions.Single();
    if(plan.MaximumSurfaceSlopePercent<25||plan.MaximumSurfaceSlopePercent>28)throw new Exception("Unexpected graded surface slope");
    if(!plan.Definition.DesignNotes.Any(n=>n.Contains("Steep pavement")))throw new Exception("Missing steep surface warning");
});
Console.WriteLine($"{passed} passed; {failed} failed");return failed==0?0:1;
