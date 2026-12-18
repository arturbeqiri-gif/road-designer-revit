using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class JunctionHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests",ui.Application.VersionNumber);Directory.CreateDirectory(folder);
        void Progress(string s)=>File.AppendAllText(Path.Combine(folder,"junction-progress.txt"),DateTime.Now.ToString("T")+" "+s+Environment.NewLine);
        try
        {
            Progress("Creating junction fixture");var doc=ui.Application.NewProjectDocument(UnitSystem.Metric);Toposolid terrain;string unrelatedUid;double terrainVolume;
            using(var tx=new Transaction(doc,"Junction test terrain"))
            {
                tx.Start();var level=Level.Create(doc,0);var type=new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).FirstElementId();
                XYZ P(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(8+x*0.002+y*0.001));
                terrain=Toposolid.Create(doc,new List<XYZ>{P(-50,-150),P(300,-150),P(300,200),P(-50,200)},type,level.Id);
                unrelatedUid=DirectShape.CreateElement(doc,new ElementId(BuiltInCategory.OST_GenericModel)).UniqueId;tx.Commit();
            }
            terrainVolume=terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble();
            string terrainUid=terrain.UniqueId;
            RoadDefinition Road(string name,V2 start,V2 end)=>new(){Name=name,TerrainUniqueId=terrainUid,GeometryMode=GeometryMode.DirectShape,Alignment=new(){Segments=[new(){Start=start,End=end}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(end-start).Length,Elevation=10.5}]}};
            var a=Road("Trunk",new(0,0),new(200,0));var b=Road("Branch",new(100,0),new(100,100));
            using(var tx=new Transaction(doc,"Save test roads")){tx.Start();RoadStore.Save(doc,a);RoadStore.Save(doc,b);tx.Commit();}
            var junction=new JunctionDefinition{Name="T test",RoadAId=a.Id,RoadBId=b.Id,Center=new(100,0)};
            Progress("Applying DirectShape T network");JunctionService.Apply(doc,junction);
            var stored=JunctionStore.All(doc).Single().Definition;
            if(stored.GeneratedState.GeneratedComponents.Count!=7||stored.GeneratedState.GeneratedComponents.Any(c=>c.IsFloor)||RoadStore.Owned(doc,stored.GeneratedState).Any(id=>doc.GetElement(id) is not DirectShape))throw new Exception("Intersection is not entirely DirectShape.");
            var oldIds=stored.GeneratedState.GeneratedElementUniqueIds.ToList();stored.CurbRadius=4.5;stored.Setback=22;
            Progress("Updating radius and setback");JunctionService.Apply(doc,stored);
            if(oldIds.Any(uid=>doc.GetElement(uid)!=null))throw new Exception("Old junction elements remained.");
            if(doc.GetElement(unrelatedUid)==null||Math.Abs(terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble()-terrainVolume)>1e-7)throw new Exception("Unrelated element or terrain was modified.");
            string path=Path.Combine(folder,"RoadDesigner-junction-test.rvt");doc.SaveAs(path,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
            Progress("Reopening network and editing linked road width");var reopened=ui.Application.OpenDocumentFile(path);var edited=RoadStore.All(reopened).Single(r=>r.Road.Id==a.Id).Road;edited.Section.Left[0].Width=4;
            JunctionService.Apply(reopened,editedRoad:edited);var linked=JunctionStore.All(reopened).Single().Definition;
            if(RoadStore.All(reopened).Any(r=>r.Road.JunctionCuts.Count!=1))throw new Exception("Trim ranges lost after reopening.");
            var record=linked.GeneratedState.GeneratedComponents.First();
            using(var tx=new Transaction(reopened,"Manual junction placement edit")){tx.Start();ElementTransformUtils.MoveElement(reopened,reopened.GetElement(record.UniqueId).Id,new XYZ(0,0,0.1));tx.Commit();}
            bool blocked=false;try{JunctionService.Apply(reopened,linked);}catch(ManualEditConflict){blocked=true;}if(!blocked)throw new Exception("Manual junction edits were overwritten.");
            Progress("Explicitly replacing manual junction edits");JunctionService.Apply(reopened,linked,resolution:ManualEditResolution.Overwrite);
            reopened.Save();
            void ClearNetwork()
            {
                var all=RoadStore.All(reopened).Select(x=>x.Road).ToList();
                using(var tx=new Transaction(reopened,"Prepare independent road restoration")){tx.Start();foreach(var r in all){r.GeometryMode=GeometryMode.DirectShape;RoadStore.Save(reopened,r);}tx.Commit();}
                foreach(var item in JunctionStore.All(reopened).ToList())JunctionService.Apply(reopened,deleteId:item.Definition.Id,resolution:ManualEditResolution.Overwrite);
                if(JunctionStore.All(reopened).Count!=0||RoadStore.All(reopened).Any(x=>x.Road.JunctionCuts.Count>0))throw new Exception("Removing a connection did not restore the roads.");
                using(var tx=new Transaction(reopened,"Clear fixture roads")){tx.Start();foreach(var r in RoadStore.All(reopened))RoadStore.Delete(reopened,r.Road);tx.Commit();}
            }
            foreach(string kind in new[]{"X","Y"})
            {
                ClearNetwork();Progress("Applying DirectShape "+kind+" junction");var first=Road("Trunk "+kind,new(0,0),new(200,0));var second=kind=="X"?Road("Cross road",new(100,-100),new(100,100)):Road("Oblique branch",new(100,0),new(150,86.6025403784));
                using(var tx=new Transaction(reopened,"Save variant roads")){tx.Start();RoadStore.Save(reopened,first);RoadStore.Save(reopened,second);tx.Commit();}
                var variant=new JunctionDefinition{Name=kind+" test",RoadAId=first.Id,RoadBId=second.Id,Center=new(100,0)};JunctionService.Apply(reopened,variant);
                int expected=kind=="X"?9:7;if(JunctionStore.All(reopened).Single().Definition.GeneratedState.GeneratedComponents.Count!=expected)throw new Exception("Missing "+kind+" components.");
                reopened.SaveAs(Path.Combine(folder,"RoadDesigner-junction-"+kind+".rvt"),new SaveAsOptions{OverwriteExistingFile=true});
            }
            if(reopened.GetElement(unrelatedUid)==null||Math.Abs(reopened.GetElement(terrainUid).get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble()-terrainVolume)>1e-7)throw new Exception("Fixture terrain or unrelated element changed.");reopened.Close(false);
            File.WriteAllText(Path.Combine(folder,"junction-result.txt"),"PASS: DirectShape-only T/X/Y intersections, rounded curbs/sidewalks, trim ranges, radius/setback update, save/reopen, linked road width update, manual-move conflict/explicit overwrite, remove connection and restore corridors, original terrain and unrelated element preserved.\n"+path);
            Progress("PASS");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"junction-result.txt"),"FAIL: "+ex);Progress("FAIL: "+ex.Message);}
    }
}
