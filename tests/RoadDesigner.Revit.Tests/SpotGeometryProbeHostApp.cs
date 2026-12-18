using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
namespace RoadDesigner.Revit.Tests;

public sealed class SpotGeometryProbeHostApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");var lines=new List<string>();
        string P(XYZ? p)=>p==null?"null":$"({p.X:R},{p.Y:R},{p.Z:R})";
        try
        {
            var doc=ui.Application.OpenDocumentFile(Path.Combine(folder,"RoadDesigner-mixed-user-input.rvt"));
            foreach(var s in new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>())
            {
                var view=(View)doc.GetElement(s.OwnerViewId);lines.Add($"SPOT {s.Id.Value} type={s.Name} origin={P(s.Origin)} text={P(s.IsTextPositionAdjustable()?s.TextPosition:null)} leader={s.HasLeader} view={view.Id.Value} {view.Name} {view.ViewType} viewOrigin={P(view.Origin)} direction={P(view.ViewDirection)} refsAvailable={s.AreReferencesAvailable}");
                foreach(Reference r in s.References)
                {
                    var e=doc.GetElement(r.ElementId);var geometry=e.GetGeometryObjectFromReference(r);lines.Add($"REF {r.ElementId.Value} {e.GetType().Name} {r.ElementReferenceType} globalPoint={P(r.GlobalPoint)} stable={r.ConvertToStableRepresentation(doc)} geom={geometry?.GetType().Name}");
                    if(geometry is Face face){var projected=face.Project(s.Origin);lines.Add($"face projection={P(projected?.XYZPoint)} normal={P(projected==null?null:face.ComputeNormal(projected.UVPoint))}");}
                    if(geometry is Edge edge)lines.Add($"edge projection={P(edge.AsCurve().Project(s.Origin)?.XYZPoint)}");
                    using var tx=new Transaction(doc,"Probe original spot reference");tx.Start();
                    var bend=s.HasLeader&&s.LeaderHasShoulder?s.LeaderShoulderPosition:s.Origin+view.RightDirection;var end=s.HasLeader?s.LeaderEndPosition:s.Origin+view.RightDirection*2;
                    void Probe(string name,Reference reference,XYZ point)
                    {
                        using var sub=new SubTransaction(doc);sub.Start();try{var made=doc.Create.NewSpotElevation(view,reference,s.Origin,bend,end,point,s.HasLeader);lines.Add(name+" PASS "+P(made.Origin));}catch(Exception ex){lines.Add(name+" FAIL "+ex.Message);}finally{sub.RollBack();}
                    }
                    Probe("Original reference",r,s.Origin);Probe("Element reference",new Reference(e),s.Origin);
                    foreach(var mode in new[]{"Global","View"})
                    {
                        using var options=new Options{ComputeReferences=true};if(mode=="View")options.View=view;else options.DetailLevel=ViewDetailLevel.Fine;
                        var faces=e.get_Geometry(options).OfType<Solid>().SelectMany(sol=>sol.Faces.Cast<Face>()).ToList();
                        foreach(var f in faces)
                        {
                            var ray=Line.CreateBound(new XYZ(s.Origin.X,s.Origin.Y,-10000),new XYZ(s.Origin.X,s.Origin.Y,10000));if(f.Reference==null||f.Intersect(ray,out IntersectionResultArray hits)!=SetComparisonResult.Overlap||hits==null)continue;
                            foreach(IntersectionResult h in hits)Probe(mode+" face "+f.Reference.ConvertToStableRepresentation(doc),f.Reference,h.XYZPoint);
                        }
                    }
                    tx.RollBack();
                }
            }
            doc.Close(false);
        }
        catch(Exception ex){lines.Add("FAIL: "+ex);}
        File.WriteAllLines(Path.Combine(folder,"spot-probe.txt"),lines);
    }
}
