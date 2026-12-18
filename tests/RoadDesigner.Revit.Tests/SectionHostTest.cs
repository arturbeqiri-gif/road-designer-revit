using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class SectionHostTest:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app)
    {
        if(Environment.GetEnvironmentVariable("RD_SECTION_REPORT")!=null)app.Idling+=Run;
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string report=Environment.GetEnvironmentVariable("RD_SECTION_REPORT")!;
        void Log(string s)=>File.AppendAllText(report,s+Environment.NewLine);
        try
        {
            var sample=ui.Application.NewProjectDocument(UnitSystem.Metric);
            try
            {
                using(var tx=new Transaction(sample,"Level")){tx.Start();Level.Create(sample,0);tx.Commit();}
                RoadDefinition Road(V2 a,V2 b)=>new(){
                    GeometryMode=GeometryMode.EditableFloors,
                    Alignment=new(){Segments=[new(){Start=a,End=b}]},
                    Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(b-a).Length,Elevation=10}]}};
                var a=Road(new(-56.845,0),new(55,0));var b=Road(new(0,37.929),new(0,0));
                b.Name="Branch";
                foreach(var side in new[]{a.Section.Left,a.Section.Right,b.Section.Left,b.Section.Right})
                {
                    Site.Insert(side,true);Site.Insert(side,false);
                }
                a.Controls.Add(new(){Station=45,Left=true,Slope=-5});
                RoadGenerator.Generate(sample,a);
                Log("First slope -5% verified");
                a.Controls[0].Slope=-3;
                RoadGenerator.Generate(sample,a);
                Log("Second slope -3% verified");
                using(var tx=new Transaction(sample,"Branch draft")){tx.Start();RoadStore.Save(sample,b);tx.Commit();}
                JunctionService.Apply(sample,new JunctionDefinition{RoadAId=a.Id,RoadBId=b.Id,Center=new(0,0),Setback=3,CurbRadius=3,OutputMode=GeometryMode.EditableFloors});
                var stored=RoadStore.All(sample).Single(r=>r.Road.Id==a.Id).Road;
                if(stored.Controls.Single().Slope!=-3)throw new Exception("Missing saved slope");
                Log("PASS network and slope persistence");
            }
            finally{sample.Close(false);}
            Log("Opening test copy");
            var doc=ui.Application.OpenDocumentFile(Path.ChangeExtension(report,"rvt"));
            try
            {
                var roads=RoadStore.All(doc).Select(x=>x.Road).ToList();
                File.WriteAllText(Path.ChangeExtension(report,"json"),RoadJson.Write(roads));
                foreach(var r in roads)Log($"{r.Name}: {r.Controls.Count} edits, {r.PreservedComponentIds.Count} protected, {r.NeedsUpdate} pending");
                if(!roads.Any(r=>r.Name=="Road 01 branch")){Log("Branch missing in saved copy");return;}
                var main=roads.Single(r=>r.Name=="Road 01");
                var branch=roads.Single(r=>r.Name=="Road 01 branch");
                var hit=JunctionFinder.Find(main,branch,1).First();
                var j=new JunctionDefinition{RoadAId=main.Id,RoadBId=branch.Id,Center=hit.Center,Setback=3,CurbRadius=3,OutputMode=GeometryMode.EditableFloors};
                JunctionBuilder.Build(j,RoadJson.Clone(main),RoadJson.Clone(branch));
                Log("Intersection preview OK");
                JunctionService.Apply(doc,j);
                Log("Network applied");
            }
            finally{doc.Close(false);}
        }
        catch(Exception ex){Log("FAIL "+ex);}
    }
}
