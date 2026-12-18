using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Terrain;
namespace RoadDesigner.Revit.Tests;

public sealed class CurveHostTest:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app)
    {
        if(Environment.GetEnvironmentVariable("RD_CURVE_REPORT")!=null)app.Idling+=Run;
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string report=Environment.GetEnvironmentVariable("RD_CURVE_REPORT")!;
        void Log(string s)=>File.AppendAllText(report,s+Environment.NewLine);
        try
        {
            Log("Opening copy");
            var doc=ui.Application.OpenDocumentFile(Path.ChangeExtension(report,"rvt"));
            try
            {
                var segments=new List<AlignmentSegment>();
                V2 P(XYZ p)=>new(Metric.ToMetres(p.X),Metric.ToMetres(p.Y));
                foreach(string token in Environment.GetEnvironmentVariable("RD_CURVE_IDS")!.Split(','))
                {
                    var c=((CurveElement)doc.GetElement(new ElementId(long.Parse(token)))).GeometryCurve;
                    var s=new AlignmentSegment{Start=P(c.GetEndPoint(0)),End=P(c.GetEndPoint(1))};
                    if(c is Arc a){s.Center=P(a.Center);s.Sweep=Math.Sign(a.Normal.Z)*a.Length/a.Radius;}
                    segments.Add(s);
                }
                var axis=HorizontalAlignment.Order(segments);
                var origin=axis.Segments[0].Start;
                foreach(var s in axis.Segments){s.Start-=origin;s.End-=origin;if(s.IsArc)s.Center-=origin;}
                var road=new RoadDefinition{Alignment=axis,Origin=new(origin.X,origin.Y,0),
                    TerrainUniqueId=new FilteredElementCollector(doc).OfClass(typeof(Toposolid)).FirstElement().UniqueId};
                ToposolidSampler.Initialize(doc,road);
                File.WriteAllText(Path.ChangeExtension(report,"json"),RoadJson.Write(road));
                var stations=CorridorBuilder.Stations(road);
                Log($"Length {road.Length} m, min spacing {stations.Zip(stations.Skip(1),(a,b)=>b-a).Min()} m");
                foreach(bool edited in new[]{false,true})
                {
                    using var group=new TransactionGroup(doc,"Test curve");
                    group.Start();
                    try
                    {
                        road.GeometryMode=GeometryMode.EditableFloors;
                        var copy=RoadJson.Clone(road);
                        if(edited)
                        {
                            copy.Controls.Add(new(){Left=true,Station=60,Slope=-5});
                            copy.Controls.Add(new(){Station=50.427,Slope=-4});
                        }
                        RoadGenerator.Generate(doc,copy);
                        if(copy.GeneratedComponents.Any(c=>!c.IsFloor&&!c.Name.Contains("Ground fill")))throw new Exception("A road component was not created as Floor");
                        Log($"PASS edited={edited} {copy.GeneratedComponents.Count} components, {copy.GeneratedComponents.Count(c=>c.IsFloor)} floors. "+string.Join(" / ",copy.GenerationNotes));
                    }
                    catch(Exception ex){Log($"FAIL edited={edited} "+ex);}
                    finally{group.RollBack();}
                }
            }
            finally{doc.Close(false);}
        }
        catch(Exception ex){Log("FAIL "+ex);}
    }
}
