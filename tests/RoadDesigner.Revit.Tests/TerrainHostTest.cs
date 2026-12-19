using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Terrain;
using System.IO;
namespace RoadDesigner.Revit.Tests;

public sealed class TerrainHostTest:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app)
    {
        if(Environment.GetEnvironmentVariable("RD_TERRAIN_REPORT")!=null)app.Idling+=Run;
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;
        ui.Idling-=Run;
        void Log(string s)=>File.AppendAllText(Environment.GetEnvironmentVariable("RD_TERRAIN_REPORT")!,s+Environment.NewLine);
        try
        {
            Log("Started");
            var doc=ui.Application.NewProjectDocument(UnitSystem.Metric);
            try
            {
                Toposolid terrain;
                using(var tx=new Transaction(doc,"Test terrain"))
                {
                    tx.Start();
                    var level=Level.Create(doc,0);
                    var type=new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).FirstElementId();
                    XYZ P(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(10));
                    terrain=Toposolid.Create(doc,new List<XYZ>{P(5,-20),P(50,-20),P(50,20),P(5,20)},type,level.Id);
                    tx.Commit();
                }
                double Volume()=>terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble();
                var original=Volume();
                var road=new RoadDefinition{GeometryMode=GeometryMode.EditableFloors,Alignment=new(){Segments=[new(){Start=new(0,0),End=new(25,0)}]}};
                ToposolidSampler.Initialize(doc,road);
                RoadGenerator.Generate(doc,road);
                if(road.Ground.Any(p=>p.IsAvailable))throw new Exception("Fabricated ground");
                Log("No terrain OK");
                road.TerrainUniqueId=terrain.UniqueId;
                ToposolidSampler.Initialize(doc,road);
                if(road.Ground.Count!=0)throw new Exception("Linked terrain was sampled");
                foreach(double elevation in new[]{9.96,11.0}){
                    foreach(var point in road.Profile.Points)point.Elevation=elevation;
                    RoadGenerator.Generate(doc,road);
                    if(Math.Abs(Volume()-original)>.00001)throw new Exception("Terrain volume changed");
                    if(road.GeneratedComponents.Any(c=>c.Name.Contains("Ground fill")))throw new Exception("Unexpected fill");
                }
                var branch=RoadJson.Clone(road);
                branch.Id=Guid.NewGuid();branch.Name="Branch";branch.GeometryMode=GeometryMode.DirectShape;
                branch.Alignment.Segments=[new(){Start=new(12,0),End=new(12,25)}];
                branch.GeneratedComponents.Clear();branch.GeneratedElementUniqueIds.Clear();branch.GeneratedAuxiliaryUniqueIds.Clear();
                using(var tx=new Transaction(doc,"Save test branch")){
                    tx.Start();RoadDesigner.Revit.Persistence.RoadStore.Save(doc,branch);tx.Commit();
                }
                var junction=new RoadDesigner.Core.Junctions.JunctionDefinition{RoadAId=road.Id,RoadBId=branch.Id,Center=new(12,0),CurbRadius=2,Setback=7};
                RoadDesigner.Revit.Services.JunctionService.Apply(doc,junction);
                if(RoadDesigner.Revit.Persistence.RoadStore.All(doc).Any(x=>x.Road.JunctionCuts.Count!=1))throw new Exception("Missing cut");
                RoadDesigner.Revit.Services.JunctionService.Apply(doc,deleteId:junction.Id);
                foreach(var entry in RoadDesigner.Revit.Persistence.RoadStore.All(doc)){
                    if(entry.Road.JunctionCuts.Count!=0||entry.Road.GeneratedComponents.Count==0)throw new Exception("Road was not restored");
                }
                if(RoadDesigner.Revit.Persistence.JunctionStore.All(doc).Count!=0||Math.Abs(Volume()-original)>.00001)throw new Exception("Intersection or terrain changed unexpectedly");
                Log("PASS");
            }
            finally{doc.Close(false);}
        }
        catch(Exception ex){Log("FAIL "+ex);}
    }
}
