using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.VerticalProfile;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Terrain;
using RoadDesigner.UI.Views;
using System.Windows.Interop;
using RoadDesigner.Revit.Services;
namespace RoadDesigner.Revit.Commands;

public abstract class RoadCommand:IExternalCommand
{
    public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
    {
        try{if(data.Application.ActiveUIDocument==null){TaskDialog.Show("Road Designer","Open a Revit project first.");return Result.Cancelled;}Run(data.Application);return Result.Succeeded;}
        catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
        catch(Exception ex){message=ex.Message;TaskDialog.Show("Road Designer",ex.Message);return Result.Failed;}
    }
    protected abstract void Run(UIApplication app);
    public static void Edit(UIApplication app,RoadDefinition road,string tab)
    {
        var doc=app.ActiveUIDocument.Document;
        while(true)
        {
            var editor=new RoadEditor(road,tab,terrain:ToposolidSampler.Capture(doc,road));new WindowInteropHelper(editor).Owner=app.MainWindowHandle;
            if(editor.ShowDialog()!=true)return;
            road=editor.Model.Road;
            if(editor.PickGround)
            {
                try
                {
                    var selected=app.ActiveUIDocument.Selection.PickObject(ObjectType.Element,new CreateRoadCommand.Filter(e=>e is Toposolid),"Select Toposolid");
                    road.TerrainUniqueId=doc.GetElement(selected).UniqueId;
                    ToposolidSampler.Sample(doc,road,allowGaps:true);
                }
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){}
                tab="Alignment";continue;
            }
            if(editor.ReplaceAlignment)
            {
                try{var alignment=AlignmentPicker.Pick(app,road.Origin);if(alignment!=null){var candidate=RoadJson.Clone(road);double scale=alignment.Length/road.Length;candidate.Alignment=alignment;foreach(var p in candidate.Profile.Points){p.Station*=scale;p.CurveLength*=scale;}candidate.Profile.Points[^1].Station=alignment.Length;ToposolidSampler.Sample(doc,candidate,allowGaps:true);candidate.Validate();road=candidate;}}
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){}
                catch(Exception ex){TaskDialog.Show("Alignment unchanged",ex.Message);}
                tab="Preview";continue;
            }
            if(editor.Generate)Apply(app,road);
            else{using var t=new Transaction(doc,"Save road draft definition");t.Start();RoadStore.Save(doc,road);t.Commit();}
            return;
        }
    }
    public static void Apply(UIApplication app,RoadDefinition road)
    {
        var doc=app.ActiveUIDocument.Document;bool connected=road.JunctionCuts.Count>0||JunctionStore.All(doc).Any(j=>j.Definition.RoadAId==road.Id||j.Definition.RoadBId==road.Id);
        void Generate(ManualEditResolution resolution)
        {
            if(connected)JunctionService.Apply(doc,editedRoad:road,resolution:resolution);
            else
            {
                RoadGenerator.Generate(doc,road,resolution);
                ReportTerrainGaps([road]);
            }
        }
        try{Generate(ManualEditResolution.RequireChoice);}
        catch(ManualEditConflict conflict)
        {
            var dialog=new TaskDialog("Manual road edits"){MainInstruction="Some generated components were edited in Revit",MainContent=conflict.Message+"\nPreserving freezes the entire affected component, across all its station chunks. Its design preview may differ from the model.",CommonButtons=TaskDialogCommonButtons.Cancel};
            if(!connected)dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Preserve manual edits","Regenerate other components; keep these components unchanged.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Replace manual edits from road parameters","The detected manual changes will be discarded.");
            var choice=dialog.Show();if(choice==TaskDialogResult.CommandLink1&&!connected)Generate(ManualEditResolution.Preserve);else if(choice==TaskDialogResult.CommandLink2)Generate(ManualEditResolution.Overwrite);
        }
    }
    internal static void ReportTerrainGaps(IEnumerable<RoadDefinition> roads)
    {
        var gaps=roads.SelectMany(r=>r.GenerationNotes.Where(n=>n.StartsWith("Uncut terrain:",StringComparison.Ordinal))
            .Select(n=>r.Name+" - "+n)).ToList();
        if(gaps.Count>0)TaskDialog.Show("Road Designer","Floors created. Check terrain contact in these areas:\n"+string.Join("\n",gaps));
    }
    protected static RoadDefinition? Choose(UIApplication app)
    {
        var roads=RoadStore.All(app.ActiveUIDocument.Document).Select(x=>x.Road).ToList();
        var ids=app.ActiveUIDocument.Selection.GetElementIds();
        var selected=roads.FirstOrDefault(r=>ids.Any(id=>ComponentOwnership.RoadId(app.ActiveUIDocument.Document.GetElement(id))==r.Id));
        if(selected!=null)return selected;
        if(roads.Count==1)return roads[0];
        return ManagerWindow.Pick(app,roads);
    }
}
[Transaction(TransactionMode.Manual)] public sealed class CreateRoadCommand:RoadCommand
{
    protected override void Run(UIApplication app)
    {
        var ui=app.ActiveUIDocument;var doc=ui.Document;
        string terrainId="";
        if(new FilteredElementCollector(doc).OfClass(typeof(Toposolid)).Any())
        {
            var dialog=new TaskDialog("Road Designer"){MainInstruction="Choose terrain for this road",CommonButtons=TaskDialogCommonButtons.Cancel};
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Select Toposolid for excavation and fill on Apply");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Design without terrain");
            var result=dialog.Show();
            if(result==TaskDialogResult.CommandLink1)
                terrainId=doc.GetElement(ui.Selection.PickObject(ObjectType.Element,new Filter(e=>e is Toposolid),"Select existing Toposolid")).UniqueId;
            else if(result!=TaskDialogResult.CommandLink2)return;
        }
        var alignment=AlignmentPicker.Pick(app,new V3(0,0,0));if(alignment==null)return;
        var origin=new V3(alignment.Segments[0].Start.X,alignment.Segments[0].Start.Y,0);
        foreach(var segment in alignment.Segments){segment.Start-=origin.XY;segment.End-=origin.XY;if(segment.IsArc)segment.Center-=origin.XY;}
        var road=new RoadDefinition{Name=$"Road {RoadStore.All(doc).Count+1:00}",Origin=origin,TerrainUniqueId=terrainId,Alignment=alignment,GeometryMode=GeometryMode.EditableFloors};
        ToposolidSampler.Initialize(doc,road);
        Edit(app,road,"Profile");
    }
    internal sealed class Filter(Func<Element,bool> accept):ISelectionFilter{public bool AllowElement(Element e)=>accept(e);public bool AllowReference(Reference r,XYZ p)=>false;}
}
[Transaction(TransactionMode.Manual)] public sealed class EditProfileCommand:RoadCommand{protected override void Run(UIApplication a){var r=Choose(a);if(r!=null){ToposolidSampler.Sample(a.ActiveUIDocument.Document,r,allowGaps:true);Edit(a,r,"Profile");}}}
[Transaction(TransactionMode.Manual)] public sealed class EditSectionCommand:RoadCommand
{
    protected override void Run(UIApplication a)
    {
        var choice=new TaskDialog("Cross sections"){MainInstruction="Edit a road section or manage the library",CommonButtons=TaskDialogCommonButtons.Cancel};choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Edit section of an existing road");choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Create / edit reusable sections");var result=choice.Show();
        if(result==TaskDialogResult.CommandLink1){var r=Choose(a);if(r!=null)Edit(a,r,"Section");}
        else if(result==TaskDialogResult.CommandLink2){var dummy=new RoadDefinition{Alignment=new(){Segments=[new(){Start=new(0,0),End=new(100,0)}]},Profile=new(){Points=[new(){Station=0},new(){Station=100}]}};var editor=new RoadEditor(dummy,"Section",true);new WindowInteropHelper(editor).Owner=a.MainWindowHandle;editor.ShowDialog();}
    }
}
[Transaction(TransactionMode.Manual)] public sealed class GenerateCommand:RoadCommand{protected override void Run(UIApplication a){var r=Choose(a);if(r!=null)Apply(a,r);}}
[Transaction(TransactionMode.Manual)] public sealed class ManagerCommand:RoadCommand{protected override void Run(UIApplication a)=>ManagerWindow.Show(a);}
