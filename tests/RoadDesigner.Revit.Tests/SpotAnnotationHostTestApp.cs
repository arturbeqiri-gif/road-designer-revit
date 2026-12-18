using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class SpotAnnotationHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        void Progress(string s)=>File.AppendAllText(Path.Combine(folder,"spot-progress.txt"),DateTime.Now.ToString("T")+" "+s+Environment.NewLine);
        try
        {
            var doc=ui.Application.NewProjectDocument(UnitSystem.Metric);Toposolid terrain;Level roadLevel;ViewPlan view;
            using(var tx=new Transaction(doc,"Create annotation test terrain and plan"))
            {
                tx.Start();var groundLevel=Level.Create(doc,0);roadLevel=Level.Create(doc,Metric.ToFeet(10));var type=new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).FirstElementId();
                XYZ P(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(8));terrain=Toposolid.Create(doc,new List<XYZ>{P(-50,-100),P(400,-100),P(400,200),P(-50,200)},type,groundLevel.Id);
                var viewType=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t=>t.ViewFamily==ViewFamily.FloorPlan);view=ViewPlan.Create(doc,viewType.Id,roadLevel.Id);tx.Commit();
            }
            RoadDefinition Road(string name,V2 from,V2 to)=>new(){Name=name,TerrainUniqueId=terrain.UniqueId,GeometryMode=GeometryMode.EditableFloors,Alignment=new(){Segments=[new(){Start=from,End=to}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(to-from).Length,Elevation=10}]}};
            (Reference Reference,XYZ Point) Top(IEnumerable<ElementId> ids,V2 xy)
            {
                var matches=new List<(Reference,XYZ)>();foreach(var id in ids)
                {
                    var e=doc.GetElement(id);using var options=new Options{ComputeReferences=true};foreach(var solid in e.get_Geometry(options).OfType<Solid>())foreach(Face f in solid.Faces)
                    {if(f.Reference==null)continue;var box=f.GetBoundingBox();if(f.ComputeNormal((box.Min+box.Max)*0.5).Z<0.1)continue;var ray=Line.CreateBound(new(Metric.ToFeet(xy.X),Metric.ToFeet(xy.Y),-1000),new(Metric.ToFeet(xy.X),Metric.ToFeet(xy.Y),1000));if(f.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null)foreach(IntersectionResult h in hits)matches.Add((f.Reference,h.XYZPoint));}
                }
                return matches.OrderByDescending(m=>m.Item2.Z).First();
            }
            SpotDimension Add(IEnumerable<ElementId> ids,V2 xy,bool leader=false,bool coordinate=false)
            {
                var hit=Top(ids,xy);var bend=hit.Point+new XYZ(2,2,0);var end=hit.Point+new XYZ(4,2,0);
                var spot=coordinate?doc.Create.NewSpotCoordinate(view,hit.Reference,hit.Point,bend,end,hit.Point,leader):doc.Create.NewSpotElevation(view,hit.Reference,hit.Point,bend,end,hit.Point,leader);
                if(!coordinate){var prefix=spot.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_PREFIX);if(prefix!=null&&!prefix.IsReadOnly)prefix.Set("DESIGN ");}return spot;
            }
            var main=Road("Urban main",new(0,0),new(200,0));RoadGenerator.Generate(doc,main);var branch=Road("Branch without sidewalks",new(100,0),new(100,100));branch.Section.Left.RemoveAll(c=>c.Type==ComponentType.Sidewalk);branch.Section.Right.RemoveAll(c=>c.Type==ComponentType.Sidewalk);
            string unrelatedSpot;
            using(var tx=new Transaction(doc,"Place user spot elevations and coordinates"))
            {
                tx.Start();RoadStore.Save(doc,branch);Add(RoadStore.Owned(doc,main),new(30,1),true);var pinned=Add(RoadStore.Owned(doc,main),new(100,0.5));pinned.Pinned=true;Add(RoadStore.Owned(doc,main),new(40,-1),false,true);
                var loop=new CurveLoop();XYZ[] p=[new(Metric.ToFeet(250),0,0),new(Metric.ToFeet(260),0,0),new(Metric.ToFeet(260),Metric.ToFeet(10),0),new(Metric.ToFeet(250),Metric.ToFeet(10),0)];for(int i=0;i<4;i++)loop.Append(Line.CreateBound(p[i],p[(i+1)%4]));var floorType=new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().First(t=>!t.IsFoundationSlab);var unrelated=Floor.Create(doc,new List<CurveLoop>{loop},floorType.Id,roadLevel.Id);doc.Regenerate();unrelatedSpot=Add([unrelated.Id],new(255,5)).UniqueId;tx.Commit();
            }
            var before=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().Select(s=>new{Id=s.UniqueId,Type=s.GetTypeId(),Origin=s.Origin,Leader=s.HasLeader,Pinned=s.Pinned,Prefix=s.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_PREFIX)?.AsString()}).ToList();
            void Check(int expected)
            {
                var spots=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().ToList();if(spots.Count!=expected||doc.GetElement(unrelatedSpot)==null)throw new Exception("Annotations or unrelated spot lost");
                foreach(var old in before.Where(s=>s.Id!=unrelatedSpot)){var s=spots.SingleOrDefault(s=>new V2(s.Origin.X-old.Origin.X,s.Origin.Y-old.Origin.Y).Length<1e-6);if(s==null||s.GetTypeId()!=old.Type||s.HasLeader!=old.Leader||s.Pinned!=old.Pinned||s.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_PREFIX)?.AsString()!=old.Prefix)throw new Exception("Spot position/type/leader/pin/prefix was not retained");}
                if(RoadStore.All(doc).Any(r=>r.Road.GeneratedAuxiliaryUniqueIds.Concat(r.Road.GeneratedComponents.SelectMany(c=>c.OwnedDependentUniqueIds)).Any(uid=>doc.GetElement(uid) is SpotDimension)))throw new Exception("User annotations became generated auxiliaries");
            }
            var junction=new JunctionDefinition{RoadAId=main.Id,RoadBId=branch.Id,Center=new(100,0),CurbRadius=3,Setback=5,OutputMode=GeometryMode.EditableFloors};
            Progress("Creating new intersection under existing native road spot annotations");JunctionService.Apply(doc,junction);Check(4);
            var center=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().Single(s=>Math.Abs(s.Origin.X-Metric.ToFeet(100))<1e-6);var patch=JunctionStore.All(doc).Single().Definition.GeneratedState;if(!center.References.Cast<Reference>().Any(r=>RoadStore.Owned(doc,patch).Contains(r.ElementId)))throw new Exception("Spot inside new trim was not rehosted onto intersection pavement");
            main=RoadStore.All(doc).Single(r=>r.Road.Id==main.Id).Road;foreach(var p in main.Profile.Points)p.Elevation+=0.5;Progress("Regenerating network with design elevation change");JunctionService.Apply(doc,editedRoad:main);Check(4);
            var elevated=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().Single(s=>Math.Abs(s.Origin.X-Metric.ToFeet(30))<1e-6);if(Math.Abs(elevated.Origin.Z-Metric.ToFeet(10.48))>Metric.ToFeet(0.003))throw new Exception("Spot did not evaluate updated road elevation");
            var direct=JunctionStore.All(doc).Single().Definition;direct.OutputMode=GeometryMode.DirectShape;Progress("Converting annotated network to DirectShape");JunctionService.Apply(doc,direct);Check(4);direct=JunctionStore.All(doc).Single().Definition;direct.OutputMode=GeometryMode.EditableFloors;JunctionService.Apply(doc,direct);Check(4);
            var standalone=Road("Standalone annotated road",new(0,50),new(100,50));standalone.Section.Left.RemoveAll(c=>c.Type!=ComponentType.TrafficLane);standalone.Section.Right.RemoveAll(c=>c.Type!=ComponentType.TrafficLane);RoadGenerator.Generate(doc,standalone);
            using(var tx=new Transaction(doc,"Place standalone spot")){tx.Start();Add(RoadStore.Owned(doc,standalone),new(25,53));tx.Commit();}
            foreach(var p in standalone.Profile.Points)p.Elevation+=0.25;RoadGenerator.Generate(doc,standalone);if(new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).GetElementCount()!=5)throw new Exception("Standalone regeneration lost its spot");
            var allIds=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().Select(s=>s.UniqueId).ToList();var oldFloorIds=RoadStore.Owned(doc,standalone).Select(id=>doc.GetElement(id).UniqueId).ToList();standalone.Section.Left[0].Width=1;bool blocked=false;
            try{RoadGenerator.Generate(doc,standalone);}catch(InvalidOperationException ex)when(ex.Message.Contains("outside the updated road")){blocked=true;}
            if(!blocked||allIds.Concat(oldFloorIds).Any(uid=>doc.GetElement(uid)==null))throw new Exception("Annotation outside new road did not roll back intact");
            string output=Path.Combine(folder,"RoadDesigner-spot-annotations.rvt");doc.SaveAs(output,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);var reopened=ui.Application.OpenDocumentFile(output);if(new FilteredElementCollector(reopened).OfClass(typeof(SpotDimension)).GetElementCount()!=5)throw new Exception("Spots did not persist after save/reopen");reopened.Close(false);
            File.WriteAllText(Path.Combine(folder,"spot-result.txt"),"PASS: new junction and network/standalone regeneration under user spot elevations and coordinates; spot on new trim rehosted to junction; updated elevation; native/DirectShape/native conversion; type/XY/leader/pin/prefix retained; unrelated spot preserved; no generated ownership; out-of-road rollback; save/reopen.\n"+output);Progress("PASS");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"spot-result.txt"),"FAIL: "+ex);Progress("FAIL: "+ex);}
    }
}
public sealed class SpotAndCornerHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){new SpotAnnotationHostTestApp().OnStartup(app);new MixedRoadHostTestApp().OnStartup(app);return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
}
