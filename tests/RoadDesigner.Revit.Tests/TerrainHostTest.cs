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
                if(road.Ground[0].IsAvailable||!road.Ground[^1].IsAvailable)throw new Exception("Partial coverage");
                foreach(var p in road.Profile.Points)p.Elevation=9.96;
                RoadGenerator.Generate(doc,road);
                Log(string.Join(" / ",road.GenerationNotes));
                if(Volume()>=original)throw new Exception("No excavation");
                var surface=new TerrainSurface(ToposolidSampler.Capture(doc,road));
                foreach(double x in new[]{6d,12,24,26})
                foreach(double y in new[]{-5.16,5.16})
                    if(Math.Abs(surface.Elevation(new(x,y))-10)>.0001)throw new Exception("Outside elevation changed");
                double cut=(original-Volume())*Math.Pow(.3048,3);
                Log($"Excavation {cut} m3; outside elevations OK");
                if(Math.Abs(cut-40.56)>.1)throw new Exception("Unexpected excavation volume");
                foreach(var p in road.Profile.Points)p.Elevation=11;
                RoadGenerator.Generate(doc,road);
                Log(string.Join(" / ",road.GenerationNotes));
                if(!road.GeneratedComponents.Any(c=>c.Name.Contains("Ground fill"))||Math.Abs(Volume()-original)>.01)throw new Exception("Fill / restore");
                var fills=road.GeneratedComponents.Where(c=>c.Name.Contains("Ground fill")).ToList();
                double fill=fills.Sum(c=>doc.GetElement(c.UniqueId).get_Geometry(new Options()).OfType<Solid>().Sum(s=>s.Volume))*Math.Pow(.3048,3);
                Log($"Fill {fill} m3");
                if(Math.Abs(fill-173.68)>.1)throw new Exception("Unexpected fill volume");
                road.TerrainUniqueId="";
                RoadGenerator.Generate(doc,road);
                if(road.GeneratedComponents.Any(c=>c.Name.Contains("Ground fill")))throw new Exception("Stale fill");
                Log("PASS");
            }
            finally{doc.Close(false);}
        }
        catch(Exception ex){Log("FAIL "+ex);}
    }
}
