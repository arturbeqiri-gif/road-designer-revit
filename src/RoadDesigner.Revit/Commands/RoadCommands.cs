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
    internal static void EditNetworkParking(UIApplication app)
    {
        var doc=app.ActiveUIDocument.Document;
        var roads=RoadStore.All(doc).Select(x=>x.Road).ToList();
        if(roads.Count==0){TaskDialog.Show("Parking","Create a road segment before adding parking.");return;}
        var editor=new ParkingWindow(roads,JunctionStore.All(doc).Select(x=>x.Definition).ToList());
        new WindowInteropHelper(editor).Owner=app.MainWindowHandle;
        if(editor.ShowDialog()==true&&editor.EditedRoads.Count>0)
            SaveEdits(app,editor.EditedRoads,editor.Generate);
    }

    public static void Edit(UIApplication app,RoadDefinition road,string tab)
    {
        var doc=app.ActiveUIDocument.Document;
        var neighbors=RoadStore.All(doc).Select(x=>x.Road).Where(r=>r.Id!=road.Id).ToList();
        var edited=new HashSet<Guid>();
        var surface=ToposolidSampler.DisplaySurface(doc);
        while(true)
        {
            var editor=new RoadEditor(road,tab,surface:surface,neighbors:neighbors,junctions:JunctionStore.All(doc).Select(x=>x.Definition).ToList());new WindowInteropHelper(editor).Owner=app.MainWindowHandle;
            if(editor.ShowDialog()!=true)return;
            road=editor.Model.Road;
            edited.UnionWith(editor.EditedNeighbors);
            if(editor.ReplaceAlignment)
            {
                try{var alignment=AlignmentPicker.Pick(app,road.Origin);if(alignment!=null){var candidate=RoadJson.Clone(road);double scale=alignment.Length/road.Length;candidate.Alignment=alignment;foreach(var p in candidate.Profile.Points){p.Station*=scale;p.CurveLength*=scale;}candidate.Profile.Points[^1].Station=alignment.Length;candidate.Ground.Clear();candidate.Validate();road=candidate;}}
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){}
                catch(Exception ex){TaskDialog.Show("Alignment unchanged",ex.Message);}
                tab="Preview";continue;
            }
            var changed=neighbors.Where(r=>edited.Contains(r.Id)).Append(road).ToList();
            if(!SaveEdits(app,changed,editor.Generate,editor.DeleteIntersection))return;
            if(editor.DeleteIntersection!=null){
                var refreshed=RoadStore.All(doc).Select(x=>x.Road).ToList();
                road=refreshed.Single(r=>r.Id==road.Id);neighbors=refreshed.Where(r=>r.Id!=road.Id).ToList();
                edited.Clear();tab="Preview";continue;
            }
            return;
        }
    }
    static bool SaveEdits(UIApplication app,IReadOnlyList<RoadDefinition> changed,bool generate,Guid? deleteIntersection=null)
    {
        var doc=app.ActiveUIDocument.Document;
        using var group=new TransactionGroup(doc,"Edit road designs");group.Start();
        try
        {
            using(var tx=new Transaction(doc,"Save road definitions")){
                tx.Start();foreach(var item in changed)RoadStore.Save(doc,item);
                if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not save road definitions.");
            }
            if(deleteIntersection is Guid junctionId)JunctionService.Apply(doc,deleteId:junctionId);
            if(generate){
                var pending=changed.Select(r=>r.Id).ToHashSet();
                var links=JunctionStore.All(doc).Select(x=>x.Definition).ToList();
                while(pending.Count>0){
                    var id=pending.First();
                    var current=RoadStore.All(doc).Single(x=>x.Road.Id==id).Road;
                    if(!Apply(app,current)){group.RollBack();return false;}
                    var connected=new HashSet<Guid>{id};
                    int count;
                    do{count=connected.Count;foreach(var j in links)
                        if(j.ConnectedRoadIds().Any(connected.Contains))connected.UnionWith(j.ConnectedRoadIds());
                    }while(count!=connected.Count);
                    pending.ExceptWith(connected);
                }
            }
            if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not commit road edits.");
            return true;
        }
        catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
    }
    public static bool Apply(UIApplication app,RoadDefinition road)
    {
        var doc=app.ActiveUIDocument.Document;bool connected=road.JunctionCuts.Count>0||JunctionStore.All(doc).Any(j=>j.Definition.ContainsRoad(road.Id));
        void Generate(ManualEditResolution resolution)
        {
            if(connected)JunctionService.Apply(doc,editedRoad:road,resolution:resolution);
            else
            {
                RoadGenerator.Generate(doc,road,resolution);

            }
        }
        try{Generate(ManualEditResolution.RequireChoice);}
        catch(ManualEditConflict conflict)
        {
            var dialog=new TaskDialog("Manual road edits"){MainInstruction="Some generated components were edited in Revit",MainContent=conflict.Message+"\nPreserving freezes the entire affected component, across all its station chunks. Its design preview may differ from the model.",CommonButtons=TaskDialogCommonButtons.Cancel};
            if(!connected)dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Preserve manual edits","Regenerate other components; keep these components unchanged.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Replace manual edits from road parameters","The detected manual changes will be discarded.");
            var choice=dialog.Show();if(choice==TaskDialogResult.CommandLink1&&!connected)Generate(ManualEditResolution.Preserve);else if(choice==TaskDialogResult.CommandLink2)Generate(ManualEditResolution.Overwrite);else return false;
        }
        return true;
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
    protected override void Run(UIApplication app)=>Create(app);
    internal static void Create(UIApplication app)
    {
        var ui=app.ActiveUIDocument;var doc=ui.Document;
        var alignment=AlignmentPicker.Pick(app,new V3(0,0,0));if(alignment==null)return;
        var origin=new V3(alignment.Segments[0].Start.X,alignment.Segments[0].Start.Y,0);
        foreach(var segment in alignment.Segments){segment.Start-=origin.XY;segment.End-=origin.XY;if(segment.IsArc)segment.Center-=origin.XY;}
        var road=new RoadDefinition{Name=$"Road {RoadStore.All(doc).Count+1:00}",Origin=origin,Alignment=alignment,GeometryMode=GeometryMode.EditableFloors};
        ToposolidSampler.Initialize(doc,road);
        Edit(app,road,"Profile");
    }
    internal sealed class Filter(Func<Element,bool> accept):ISelectionFilter{public bool AllowElement(Element e)=>accept(e);public bool AllowReference(Reference r,XYZ p)=>false;}
}
[Transaction(TransactionMode.Manual)] public sealed class EditProfileCommand:RoadCommand{protected override void Run(UIApplication a){var r=Choose(a);if(r!=null){Edit(a,r,"Profile");}}}
[Transaction(TransactionMode.Manual)] public sealed class EditSectionCommand:RoadCommand
{
    protected override void Run(UIApplication a)
    {
        var choice=new TaskDialog("Cross sections"){MainInstruction="Edit a road section or manage the library",CommonButtons=TaskDialogCommonButtons.Cancel};choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Edit section of an existing road");choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Create / edit reusable sections");var result=choice.Show();
        if(result==TaskDialogResult.CommandLink1){var r=Choose(a);if(r!=null)Edit(a,r,"Section");}
        else if(result==TaskDialogResult.CommandLink2)OpenLibrary(a);
    }
    internal static void OpenLibrary(UIApplication app)
    {
        var dummy=new RoadDefinition{Alignment=new(){Segments=[new(){Start=new(0,0),End=new(100,0)}]},Profile=new(){Points=[new(){Station=0},new(){Station=100}]}};
        var editor=new RoadEditor(dummy,"Section",true);new WindowInteropHelper(editor).Owner=app.MainWindowHandle;editor.ShowDialog();
    }
}
[Transaction(TransactionMode.Manual)] public sealed class GenerateCommand:RoadCommand{protected override void Run(UIApplication a){var r=Choose(a);if(r!=null)Apply(a,r);}}
[Transaction(TransactionMode.Manual)] public sealed class ManagerCommand:RoadCommand{protected override void Run(UIApplication a)=>ManagerWindow.Show(a);}
