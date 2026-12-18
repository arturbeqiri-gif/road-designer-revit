using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
using RoadDesigner.Revit.Terrain;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.UI.Views;
namespace RoadDesigner.Revit.Commands;

public static class JunctionController
{
    public static void Manage(UIApplication app,Guid? mainId=null)
    {
        var doc=app.ActiveUIDocument.Document;Guid? secondaryId=null;
        while(true)
        {
            var roads=RoadStore.All(doc).Select(r=>r.Road).ToList();if(roads.Count==0){TaskDialog.Show("Intersections","Create a road first. Then draw a branch here or select two existing roads.");return;}
            var window=new JunctionEditor(roads,JunctionStore.All(doc).Select(j=>j.Definition),mainId,secondaryId);new WindowInteropHelper(window).Owner=app.MainWindowHandle;
            if(window.ShowDialog()!=true)return;
            if(window.DrawBranchRoadId is { } id)
            {
                var trunk=roads.Single(r=>r.Id==id);var alignment=AlignmentPicker.Pick(app,new(0,0,0));if(alignment==null)continue;
                var origin=new V3(alignment.Segments[0].Start.X,alignment.Segments[0].Start.Y,0);foreach(var segment in alignment.Segments){segment.Start-=origin.XY;segment.End-=origin.XY;if(segment.IsArc)segment.Center-=origin.XY;}
                var branch=new RoadDefinition{Name=trunk.Name+" branch",TerrainUniqueId=trunk.TerrainUniqueId,Origin=origin,Alignment=alignment,Section=RoadJson.Clone(trunk.Section),SectionName=trunk.SectionName,GeometryMode=trunk.GeometryMode};
                branch.Profile.Points=[new(){Station=0},new(){Station=branch.Length}];ToposolidSampler.Sample(doc,branch);branch.Profile.Points[0].Elevation=branch.Ground[0].Elevation;branch.Profile.Points[^1].Elevation=branch.Ground[^1].Elevation;
                RoadCommand.Edit(app,branch,"Profile");if(RoadStore.All(doc).Any(r=>r.Road.Id==branch.Id)){mainId=trunk.Id;secondaryId=branch.Id;}continue;
            }
            if(window.DeleteId is { } delete)
            {
                if(TaskDialog.Show("Remove intersection","Remove this connection and regenerate the connected roads without its trim?",TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No)!=TaskDialogResult.Yes)continue;
                Run(()=>JunctionService.Apply(doc,deleteId:delete),()=>JunctionService.Apply(doc,deleteId:delete,resolution:ManualEditResolution.Overwrite));continue;
            }
            if(window.ResultDefinition is { } result)
            {
                Run(()=>JunctionService.Apply(doc,result),()=>JunctionService.Apply(doc,result,resolution:ManualEditResolution.Overwrite));mainId=result.RoadAId;secondaryId=result.RoadBId;
            }
        }
    }
    static void Run(Action apply,Action overwrite)
    {
        try{apply();}
        catch(ManualEditConflict conflict)
        {
            var dialog=new TaskDialog("Manual intersection edits"){MainInstruction="Connected components have manual changes",MainContent=conflict.Message+"\nIntersection trimming requires regeneration of these components. Cancel preserves all current geometry.",CommonButtons=TaskDialogCommonButtons.Cancel};dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Replace detected manual changes and apply network");if(dialog.Show()==TaskDialogResult.CommandLink1)overwrite();
        }
    }
}
