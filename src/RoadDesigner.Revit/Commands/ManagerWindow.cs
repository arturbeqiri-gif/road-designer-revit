using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Services;
using RoadDesigner.UI.Views;
using Microsoft.Win32;
using System.IO;
using System.Globalization;
namespace RoadDesigner.Revit.Commands;
public static class ManagerWindow
{
    sealed record RoadRow(RoadDefinition Road,string Status);
    public static RoadDefinition? Pick(UIApplication app,List<RoadDefinition> roads)
    {
        var w=new Window{Title="Choose road",Width=500,Height=400};var p=new DockPanel();w.Content=p;var list=new ListBox{ItemsSource=roads,DisplayMemberPath="Name"};var b=new Button{Content="Open",Height=35};DockPanel.SetDock(b,Dock.Bottom);p.Children.Add(b);p.Children.Add(list);b.Click+=(_,_)=>{if(list.SelectedItem!=null)w.DialogResult=true;};new WindowInteropHelper(w).Owner=app.MainWindowHandle;return w.ShowDialog()==true?(RoadDefinition)list.SelectedItem:null;
    }
    public static void Show(UIApplication app)
    {while(ShowOnce(app)){} }
    static bool ShowOnce(UIApplication app)
    {
        var doc=app.ActiveUIDocument.Document;var w=new Window{Title="Road Manager",Width=1050,Height=500};new WindowInteropHelper(w).Owner=app.MainWindowHandle;
        var root=new DockPanel();w.Content=root;
        var header=new WrapPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        var grid=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single};
        Action? deferred=null;
        RoadEditor.Button(header,"+ Create new segment",()=>{deferred=()=>CreateRoadCommand.Create(app);w.Close();});
        RoadEditor.Button(header,"Parking",()=>{
            deferred=()=>RoadCommand.EditNetworkParking(app);w.Close();
        });
        RoadEditor.Button(bar,"Intersections / branches",()=>{var id=(grid.SelectedItem as RoadRow)?.Road.Id;deferred=()=>JunctionController.Manage(app,id);w.Close();});
        RoadEditor.Button(bar,"Section library",()=>{deferred=()=>EditSectionCommand.OpenLibrary(app);w.Close();});
        RoadEditor.Button(bar,"Clean road plan",()=>{deferred=()=>{int count=RoadPlanGraphics.CleanAll(doc);TaskDialog.Show("Clean road plan",$"Clean plan outlines applied to {count} road/intersection components. 3D solids and quantities are unchanged. Edges in 3D views are unchanged.");};w.Close();});
        foreach(var (h,p) in new[]{("Road","Road.Name"),("Length m","Road.Length"),("Min m","Road.MinimumElevation"),("Max m","Road.MaximumElevation"),("Max grade %","Road.MaximumGradient"),("Status","Status"),("Updated","Road.LastUpdated"),("Generation notes","Road.GenerationNotesSummary")})grid.Columns.Add(new DataGridTextColumn{Header=h,Binding=new System.Windows.Data.Binding(p)});
        void Refresh()=>grid.ItemsSource=RoadStore.All(doc).Select(x=>new RoadRow(x.Road,RoadLifecycle.ModelStatus(doc,x.Road))).ToList();Refresh();root.Children.Add(grid);
        void Action(string name,Action<RoadDefinition> action)=>RoadEditor.Button(bar,name,()=>{if(grid.SelectedItem is RoadRow row){deferred=()=>action(row.Road);w.Close();}});
        Action("Select",r=>app.ActiveUIDocument.Selection.SetElementIds(RoadStore.Owned(doc,r)));
        Action("Zoom",r=>{var ids=RoadStore.Owned(doc,r);if(ids.Count>0)app.ActiveUIDocument.ShowElements(ids);});
        foreach(string tab in new[]{"Alignment","Profile","Section"})Action("Edit "+tab,r=>RoadCommand.Edit(app,r,tab));
        Action("Preview",r=>RoadCommand.Edit(app,r,"Preview"));
        Action("Regenerate",r=>RoadCommand.Apply(app,r));
        Action("Duplicate",r=>{var copy=RoadJson.Clone(r);copy.Id=Guid.NewGuid();copy.Name+=" copy";copy.GeneratedElementUniqueIds=[];copy.GeneratedComponents=[];copy.GeneratedAuxiliaryUniqueIds=[];copy.PreservedComponentIds=[];copy.GenerationNotes=[];copy.JunctionCuts=[];copy.NeedsUpdate=true;copy.LastUpdated=null;using var t=new Transaction(doc,"Duplicate road");t.Start();RoadStore.Save(doc,copy);t.Commit();});
        Action("Delete",r=>{int connections=JunctionStore.All(doc).Count(j=>j.Definition.ContainsRoad(r.Id));string details=connections>0?$"\nAlso remove {connections} connected intersection(s). Neighboring road geometry will be retained and marked Needs update; regenerate those roads to close the former junction gaps.":"";if(TaskDialog.Show("Delete road",$"Delete '{r.Name}', its saved definition and remaining generated components?{details}",TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No)!=TaskDialogResult.Yes)return;var result=RoadLifecycle.Delete(doc,r.Id);if(result.NeighborsNeedingUpdate>0)TaskDialog.Show("Road deleted",$"Removed the road and {result.RemovedIntersections} intersection(s). {result.NeighborsNeedingUpdate} neighboring road(s) need Regenerate to close the former junction gaps.");});
        Action("Export CSV",r=>{var d=new SaveFileDialog{Filter="CSV|*.csv",FileName=r.Name+".csv"};if(d.ShowDialog()!=true)return;var lines=new List<string>{"Component,Material,Station start m,Station end m,Length m,Area m2,Volume m3,Basis"};string Q(string s)=>"\""+s.Replace("\"","\"\"")+"\"";foreach(var m in CorridorBuilder.Build(r))lines.Add(string.Join(",",Q(m.Component),Q(m.Material),m.Start.ToString("R",CultureInfo.InvariantCulture),m.End.ToString("R",CultureInfo.InvariantCulture),(m.End-m.Start).ToString("R",CultureInfo.InvariantCulture),m.SurfaceArea.ToString("R",CultureInfo.InvariantCulture),m.Volume.ToString("R",CultureInfo.InvariantCulture),"Design mesh; earthwork excluded"));File.WriteAllLines(d.FileName,lines);});
        w.ShowDialog();
        if(deferred==null)return false;try{deferred();}catch(Autodesk.Revit.Exceptions.OperationCanceledException){}catch(Exception ex){TaskDialog.Show("Road Designer",ex.Message);}return true;
    }
}
