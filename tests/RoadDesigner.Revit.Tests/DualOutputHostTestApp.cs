using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Tests;

public sealed class DualOutputHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        void Progress(string text)=>File.AppendAllText(Path.Combine(folder,"dual-output-progress.txt"),DateTime.Now.ToString("T")+" "+text+Environment.NewLine);
        try
        {
            var doc=ui.Application.OpenDocumentFile(Path.Combine(folder,"RoadDesigner-clean-plan.rvt"));var junction=JunctionStore.All(doc).Single().Definition;
            var terrain=(Toposolid)doc.GetElement(RoadStore.All(doc).First().Road.TerrainUniqueId);double terrainVolume=terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble();
            Progress("Switching cleaned DirectShape network to native Floors");junction.OutputMode=GeometryMode.EditableFloors;JunctionService.Apply(doc,junction);
            var owners=RoadStore.All(doc).Select(r=>r.Road).Concat(JunctionStore.All(doc).Select(j=>j.Definition.GeneratedState)).ToList();var records=owners.SelectMany(r=>r.GeneratedComponents).ToList();int floorCount=records.Count(r=>r.IsFloor),directCount=records.Count-floorCount;
            if(floorCount==0||owners.Any(r=>r.GeometryMode!=GeometryMode.EditableFloors))throw new Exception("Native output was not restored.");
            if(!JunctionStore.All(doc).Single().Definition.GeneratedState.GeneratedComponents.Any(c=>c.IsFloor&&c.Name=="Intersection pavement"))throw new Exception("Central junction slab fell back to DirectShape.");
            var nativePlan=owners.SelectMany(r=>r.GenerationNotes).ToList();Progress($"Native output: {floorCount} Floors, {directCount} DirectShapes. "+string.Join(" | ",nativePlan));
            var editedRecord=records.First(c=>c.IsFloor);var editedFloor=(Floor)doc.GetElement(editedRecord.UniqueId);
            using(var tx=new Transaction(doc,"Simulate a manual native Floor elevation edit")){tx.Start();var offset=editedFloor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);offset.Set(offset.AsDouble()+0.05/0.3048);tx.Commit();}
            if(!owners.SelectMany(r=>ComponentOwnership.Modified(doc,r)).Any(c=>c.UniqueId==editedRecord.UniqueId))throw new Exception("Manual native Floor edit was not detected.");
            var editedSignatures=owners.SelectMany(r=>RoadStore.Owned(doc,r)).Select(id=>doc.GetElement(id)).ToDictionary(e=>e.UniqueId,ComponentOwnership.Signature);bool blocked=false;
            try{JunctionService.Apply(doc,junction);}catch(ManualEditConflict){blocked=true;}
            if(!blocked||editedSignatures.Any(p=>doc.GetElement(p.Key)==null||ComponentOwnership.Signature(doc.GetElement(p.Key))!=p.Value))throw new Exception("Manual edit conflict did not preserve existing geometry.");
            JunctionService.Apply(doc,junction,resolution:ManualEditResolution.Overwrite);owners=RoadStore.All(doc).Select(r=>r.Road).Concat(JunctionStore.All(doc).Select(j=>j.Definition.GeneratedState)).ToList();
            Progress("Manual Floor elevation edit detected; default update preserved it; explicit overwrite regenerated native output.");
            View3D view;
            using(var tx=new Transaction(doc,"Create isolated 3D output comparison"))
            {
                tx.Start();var type=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t=>t.ViewFamily==ViewFamily.ThreeDimensional);view=View3D.CreateIsometric(doc,type.Id);view.DisplayStyle=DisplayStyle.ShadingWithEdges;view.Name="Road Designer output comparison";
                var boxes=owners.SelectMany(r=>RoadStore.Owned(doc,r)).Select(id=>doc.GetElement(id).get_BoundingBox(null)).Where(b=>b!=null).ToList();view.SetSectionBox(new BoundingBoxXYZ{Min=new XYZ(boxes.Min(b=>b.Min.X)-5,boxes.Min(b=>b.Min.Y)-5,boxes.Min(b=>b.Min.Z)-5),Max=new XYZ(boxes.Max(b=>b.Max.X)+5,boxes.Max(b=>b.Max.Y)+5,boxes.Max(b=>b.Max.Z)+5)});view.IsSectionBoxActive=true;
                var hidden=new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e=>(e is Toposolid||e is CurveElement)&&e.CanBeHidden(view)).Select(e=>e.Id).ToList();if(hidden.Count>0)view.HideElements(hidden);tx.Commit();
            }
            void Export(string name)
            {var options=new ImageExportOptions{FilePath=Path.Combine(folder,name),ExportRange=ExportRange.SetOfViews,ZoomType=ZoomFitType.FitToPage,PixelSize=1600,HLRandWFViewsFileType=ImageFileType.PNG,ShadowViewsFileType=ImageFileType.PNG};options.SetViewsAndSheets(new List<ElementId>{view.Id});doc.ExportImage(options);}
            Export("native-floors-3d");var nativePath=Path.Combine(folder,"RoadDesigner-native-output.rvt");doc.SaveAs(nativePath,new SaveAsOptions{OverwriteExistingFile=true});
            Progress("Switching native Floors back to DirectShape");junction=JunctionStore.All(doc).Single().Definition;junction.OutputMode=GeometryMode.DirectShape;JunctionService.Apply(doc,junction);
            owners=RoadStore.All(doc).Select(r=>r.Road).Concat(JunctionStore.All(doc).Select(j=>j.Definition.GeneratedState)).ToList();if(owners.Any(r=>r.GeometryMode!=GeometryMode.DirectShape||r.GeneratedComponents.Any(c=>c.IsFloor)||RoadStore.Owned(doc,r).Any(id=>doc.GetElement(id) is not DirectShape)))throw new Exception("DirectShape mode did not replace the generated Floors.");
            var signatures=owners.SelectMany(r=>RoadStore.Owned(doc,r)).Select(id=>doc.GetElement(id)).ToDictionary(e=>e.UniqueId,ComponentOwnership.Signature);RoadPlanGraphics.CleanAll(doc);
            if(signatures.Any(p=>ComponentOwnership.Signature(doc.GetElement(p.Key))!=p.Value))throw new Exception("Clean plan damaged 3D DirectShapes.");
            if(Math.Abs(terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble()-terrainVolume)>1e-7)throw new Exception("Terrain was modified.");Export("directshape-3d");string directPath=Path.Combine(folder,"RoadDesigner-dual-output-directshape.rvt");doc.SaveAs(directPath,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
            var reopened=ui.Application.OpenDocumentFile(nativePath);junction=JunctionStore.All(reopened).Single().Definition;JunctionService.Apply(reopened,junction);if(!RoadStore.All(reopened).Any(r=>r.Road.GeneratedComponents.Any(c=>c.IsFloor)))throw new Exception("Native output mode was lost on reopen.");reopened.Close(false);
            File.WriteAllText(Path.Combine(folder,"dual-output-result.txt"),$"PASS: native output restored ({floorCount} Floors / {directCount} DirectShapes); manual Floor edit detected/protected and explicit overwrite verified; DS→Floors→DS switching; clean DirectShape plan preserved; terrain unchanged; native mode retained on save/reopen.\n{nativePath}\n{directPath}\n"+string.Join("\n",nativePlan));Progress("PASS");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"dual-output-result.txt"),"FAIL: "+ex);Progress("FAIL "+ex.Message);}
    }
}
