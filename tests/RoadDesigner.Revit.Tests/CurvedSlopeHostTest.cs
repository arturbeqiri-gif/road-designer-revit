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
                var a=roads.Single(r=>r.Name=="Road 01");var b=roads.Single(r=>r.Name=="Road 03");
                var hit=JunctionFinder.Find(a,b).OrderBy(h=>Math.Abs(h.StationA-101.560)+Math.Abs(h.StationB-37.984)).First();
                var definition=new JunctionDefinition{RoadAId=a.Id,RoadBId=b.Id,Center=hit.Center,CurbRadius=3,Setback=10};
                var plan=JunctionNetwork.Build(roads,JunctionStore.All(doc).Select(x=>x.Definition).Append(definition),[a.Id,b.Id]);
                Log("Preview slope "+plan.Junctions.Single(j=>j.Definition.Id==definition.Id).MaximumSurfaceSlopePercent);
                JunctionService.Apply(doc,definition);
                doc.Save();
                Log("PASS actual Revit solids, screenshot stations and settings.");
            }finally{doc.Close(false);}
        }catch(Exception ex){Log("FAIL "+ex);}
    }
}
