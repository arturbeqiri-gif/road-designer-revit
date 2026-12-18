using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
namespace RoadDesigner.Revit.Tests;

public sealed class PlanGraphicsHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        try
        {
            string input=Environment.GetEnvironmentVariable("RRD_PLAN_INPUT")??Path.Combine(folder,"RoadDesigner-screenshot-fixed-copy.rvt");
            var doc=ui.Application.OpenDocumentFile(input);var plan=new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v=>!v.IsTemplate&&v.Name=="Site")??new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v=>!v.IsTemplate);
            var owned=RoadStore.All(doc).SelectMany(r=>RoadStore.Owned(doc,r.Road)).Concat(JunctionStore.All(doc).SelectMany(j=>RoadStore.Owned(doc,j.Definition.GeneratedState))).Distinct().Select(id=>(DirectShape)doc.GetElement(id)).ToList();
            var signatures=owned.ToDictionary(e=>e.UniqueId,ComponentOwnership.Signature);var volume=owned.Sum(e=>e.get_Geometry(new Options()).OfType<Solid>().Sum(s=>s.Volume));
            void Export(string name)
            {
                var options=new ImageExportOptions{FilePath=Path.Combine(folder,name),ExportRange=ExportRange.SetOfViews,ZoomType=ZoomFitType.FitToPage,PixelSize=1600,HLRandWFViewsFileType=ImageFileType.PNG,ShadowViewsFileType=ImageFileType.PNG};options.SetViewsAndSheets(new List<ElementId>{plan.Id});doc.ExportImage(options);
            }
            Export("plan-before");int count=RoadPlanGraphics.CleanAll(doc);
            if(count!=owned.Count)throw new Exception("Not all road/intersection components received plan outlines.");
            foreach(var e in owned)if(ComponentOwnership.Signature(e)!=signatures[e.UniqueId])throw new Exception("3D geometry changed on "+e.Name);
            double after=owned.Sum(e=>e.get_Geometry(new Options()).OfType<Solid>().Sum(s=>s.Volume));if(Math.Abs(volume-after)>1e-8)throw new Exception("Solid volume changed.");
            Export("plan-after");var output=Path.Combine(folder,"RoadDesigner-clean-plan.rvt");doc.SaveAs(output,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
            var reopened=ui.Application.OpenDocumentFile(output);if(!RoadStore.All(reopened).Any())throw new Exception("Road definitions were lost.");RoadPlanGraphics.CleanAll(reopened);reopened.Close(false);
            File.WriteAllText(Path.Combine(folder,"plan-result.txt"),$"PASS: clean plan representations on {count} DirectShapes; element IDs, 3D solid signatures, volumes and definitions preserved; save/reopen successful.\n"+output);
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"plan-result.txt"),"FAIL: "+ex);}
    }
}
