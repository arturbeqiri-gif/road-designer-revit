using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class DirectShapeHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        void Progress(string text)=>File.AppendAllText(Path.Combine(folder,"directshape-progress.txt"),DateTime.Now.ToString("T")+" "+text+Environment.NewLine);
        try
        {
            string input=Path.Combine(folder,"RoadDesigner-editable-floors.rvt");if(!File.Exists(input))throw new Exception("Legacy migration fixture not found.");
            Progress("Opening legacy Floor fixture");var doc=ui.Application.OpenDocumentFile(input);var roads=RoadStore.All(doc).Select(x=>x.Road).ToList();var owners=roads.Concat(JunctionStore.All(doc).Select(x=>x.Definition.GeneratedState)).ToList();
            var old=owners.SelectMany(r=>RoadStore.Owned(doc,r)).Distinct().Where(id=>doc.GetElement(id) is Floor).Select(id=>doc.GetElement(id).UniqueId).ToList();if(old.Count==0)throw new Exception("Fixture contains no legacy generated Floors.");
            string unrelatedUid;
            using(var tx=new Transaction(doc,"Add unrelated floor and simulate old missing helper registrations"))
            {
                tx.Start();var template=(Floor)doc.GetElement(old[0]);var loop=new CurveLoop();XYZ[] p=[new(350,350,0),new(365,350,0),new(365,365,0),new(350,365,0)];for(int i=0;i<4;i++)loop.Append(Line.CreateBound(p[i],p[(i+1)%4]));var unrelated=Floor.Create(doc,new List<CurveLoop>{loop},template.GetTypeId(),template.LevelId);unrelatedUid=unrelated.UniqueId;
                foreach(var road in roads){road.GeneratedAuxiliaryUniqueIds=[];foreach(var c in road.GeneratedComponents)c.OwnedDependentUniqueIds=[];RoadStore.Save(doc,road);}tx.Commit();
            }
            Progress("Migrating legacy roads, including unregistered Floor helpers");foreach(var road in roads){road.GeometryMode=GeometryMode.DirectShape;RoadGenerator.Generate(doc,road);}
            if(old.Any(uid=>doc.GetElement(uid)!=null)||doc.GetElement(unrelatedUid) is not Floor)throw new Exception("Legacy road Floors were retained or unrelated Floor was deleted.");
            var updated=RoadStore.All(doc).Select(x=>x.Road).ToList();if(updated.Any(r=>r.GeometryMode!=GeometryMode.DirectShape||r.GeneratedComponents.Any(c=>c.IsFloor)||RoadStore.Owned(doc,r).Any(id=>doc.GetElement(id) is not DirectShape)))throw new Exception("Migration is not fully DirectShape.");
            string output=Path.Combine(folder,"RoadDesigner-directshape-migrated.rvt");doc.SaveAs(output,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
            var reopened=ui.Application.OpenDocumentFile(output);foreach(var road in RoadStore.All(reopened).Select(x=>x.Road).ToList())RoadGenerator.Generate(reopened,road);if(reopened.GetElement(unrelatedUid) is not Floor)throw new Exception("Unrelated Floor lost on subsequent update.");reopened.Save();reopened.Close(false);
            File.WriteAllText(Path.Combine(folder,"directshape-result.txt"),"PASS: legacy generated Floors migrated to DirectShapes; missing helper registrations handled; unrelated native Floor preserved; DirectShape-only updates after save/reopen.\n"+output);Progress("PASS");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"directshape-result.txt"),"FAIL: "+ex);Progress("FAIL "+ex.Message);}
    }
}
public sealed class HostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){new DirectShapeHostTestApp().OnStartup(app);new JunctionHostTestApp().OnStartup(app);new CurvedJunctionHostTestApp().OnStartup(app);return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
}
