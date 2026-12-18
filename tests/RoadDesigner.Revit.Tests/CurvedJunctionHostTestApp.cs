using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class CurvedJunctionHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        void Progress(string text)=>File.AppendAllText(Path.Combine(folder,"curved-progress.txt"),DateTime.Now.ToString("T")+" "+text+Environment.NewLine);
        try
        {
            Progress("Creating curved-trunk fixture");var doc=ui.Application.NewProjectDocument(UnitSystem.Metric);Toposolid terrain;
            using(var tx=new Transaction(doc,"Reproduction terrain")){tx.Start();var level=Level.Create(doc,0);var type=new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).FirstElementId();XYZ P(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(8));terrain=Toposolid.Create(doc,new List<XYZ>{P(-100,-100),P(150,-100),P(150,150),P(-100,150)},type,level.Id);tx.Commit();}
            var a=new RoadDefinition{Name="Curved trunk",TerrainUniqueId=terrain.UniqueId,GeometryMode=GeometryMode.DirectShape,Alignment=new(){Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}]}};a.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=a.Length,Elevation=10.3}];
            var hit=a.Alignment.At(25.102).Point;var direction=new V2(1,1).Unit;var start=hit-direction*11.552;var end=hit+direction*60;
            var b=new RoadDefinition{Name="Short overrun branch",TerrainUniqueId=terrain.UniqueId,GeometryMode=GeometryMode.DirectShape,Alignment=new(){Segments=[new(){Start=start,End=end}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(end-start).Length,Elevation=10.5}]}};
            using(var tx=new Transaction(doc,"Save reproduction roads")){tx.Start();RoadStore.Save(doc,a);RoadStore.Save(doc,b);tx.Commit();}
            Progress("Applying curved junction with 3m requested distance and 6m radius");var j=new JunctionDefinition{Name="Curved reproduction",RoadAId=a.Id,RoadBId=b.Id,Center=hit,Setback=3,CurbRadius=6};JunctionService.Apply(doc,j);
            var stored=JunctionStore.All(doc).Single().Definition;if(stored.GeneratedState.GeneratedComponents.Count!=7||stored.DesignNotes.Count==0)throw new Exception("Missing curved connection or fit notes.");
            var path=Path.Combine(folder,"RoadDesigner-curved-junction.rvt");doc.SaveAs(path,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
            var reopened=ui.Application.OpenDocumentFile(path);Progress("Reopening and regenerating curved junction");JunctionService.Apply(reopened,JunctionStore.All(reopened).Single().Definition);reopened.Save();reopened.Close(false);
            string input=Environment.GetEnvironmentVariable("RRD_REPRO_INPUT")??"";string sourceResult="No external snapshot requested.";
            if(File.Exists(input))
            {
                Progress("Reading copied user fixture");var userDoc=ui.Application.OpenDocumentFile(input);var roads=RoadStore.All(userDoc).Select(x=>x.Road).ToList();File.WriteAllText(Path.Combine(folder,"screenshot-roads.json"),RoadJson.Write(roads));
                var trunk=roads.FirstOrDefault(r=>r.Name=="Road 01")??roads.FirstOrDefault();var branch=roads.FirstOrDefault(r=>r.Name.Contains("branch",StringComparison.OrdinalIgnoreCase));
                if(trunk!=null&&branch!=null)
                {
                    var candidate=JunctionFinder.Find(trunk,branch).OrderBy(h=>Math.Abs(h.StationA-25.102)+Math.Abs(h.StationB-11.552)).First();
                    Progress($"User fixture: stations {candidate.StationA:F3} / {candidate.StationB:F3}");
                    JunctionService.Apply(userDoc,new(){Name="Screenshot fix",RoadAId=trunk.Id,RoadBId=branch.Id,Center=candidate.Center,Setback=3,CurbRadius=6},resolution:RoadDesigner.Revit.GeometryCreation.ManualEditResolution.Overwrite);
                    string fixedPath=Path.Combine(folder,"RoadDesigner-screenshot-fixed-copy.rvt");userDoc.SaveAs(fixedPath,new SaveAsOptions{OverwriteExistingFile=true});sourceResult="Copied user fixture also generated successfully: "+fixedPath;
                }
                else sourceResult=$"Copied saved fixture contains {roads.Count} road(s); the unsaved branch is not present.";
                userDoc.Close(false);
            }
            File.WriteAllText(Path.Combine(folder,"curved-result.txt"),"PASS: curved trunk + branch overrun; automatic distance fitting; DirectShape-only pavement/curbs/sidewalks; save/reopen/regenerate.\n"+path+"\n"+sourceResult);Progress("PASS");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"curved-result.txt"),"FAIL: "+ex);Progress("FAIL "+ex.Message);}
    }
}
