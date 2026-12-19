using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class CurvedSlopeHostTest:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){if(Environment.GetEnvironmentVariable("RD_SLOPE_INPUT")!=null)app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args){
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string input=Environment.GetEnvironmentVariable("RD_SLOPE_INPUT")!;
        string report=Path.ChangeExtension(input,"txt");
        void Log(string message)=>File.AppendAllText(report,message+Environment.NewLine);
        try{
            var doc=ui.Application.OpenDocumentFile(input);
            try{
                var roads=RoadStore.All(doc).Select(x=>x.Road).ToList();
                File.WriteAllText(Path.ChangeExtension(input,"json"),RoadJson.Write(roads));
                Log("Revit "+ui.Application.VersionBuild+" / saved roads "+roads.Count);
                var a=roads.Single(r=>r.Name=="Road 01");
                foreach(var (name,station,distance) in new[]{("Road 02",39.475,5d),("Road 03",101.560,10d)}){
                    var b=roads.Single(r=>r.Name==name);
                    var hit=JunctionFinder.Find(a,b).OrderBy(h=>Math.Abs(h.StationA-station)).First();
                    var definition=JunctionStore.All(doc).Select(x=>x.Definition).FirstOrDefault(j=>
                        new HashSet<Guid>{j.RoadAId,j.RoadBId}.SetEquals(new[]{a.Id,b.Id}))??
                        new JunctionDefinition{RoadAId=a.Id,RoadBId=b.Id};
                    definition.Center=hit.Center;definition.CurbRadius=3;definition.Setback=distance;
                    var existing=JunctionStore.All(doc).Select(x=>x.Definition).Where(j=>j.Id!=definition.Id);
                    var plan=JunctionNetwork.Build(RoadStore.All(doc).Select(x=>x.Road),existing.Append(definition),[a.Id,b.Id]);
                    var junction=plan.Junctions.Single(j=>j.Definition.Id==definition.Id);
                    Log(name+" preview slope "+junction.MaximumSurfaceSlopePercent+" / "+string.Join(" ",junction.Definition.DesignNotes));
                    JunctionService.Apply(doc,definition);
                    if(JunctionStore.All(doc).Single(j=>j.Definition.Id==definition.Id).Definition.GeneratedState.GeneratedComponents.Count==0)
                        throw new Exception("No generated intersection solids");
                }
                doc.Save();
                Log("PASS actual Revit solids, screenshot stations and settings.");
            }finally{doc.Close(false);}
        }catch(Exception ex){Log("FAIL "+ex);}
    }
}
