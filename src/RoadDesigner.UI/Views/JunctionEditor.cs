using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.UI.Controls;
namespace RoadDesigner.UI.Views;

public sealed class JunctionEditor:Window
{
    readonly List<RoadDefinition> roads;
    readonly List<JunctionDefinition> saved;
    readonly ComboBox existing=new(){DisplayMemberPath="Name"},main=new(){DisplayMemberPath="Name"},secondary=new(){DisplayMemberPath="Name"},location=new();
    readonly ComboBox output=new(){ItemsSource=Enum.GetValues<GeometryMode>()};
    readonly TextBox name=new(),radius=new(){Text="6"},setback=new(){Text="25"},snap=new(){Text="1"},elevation=new(){Text="0.25"};
    readonly CheckBox match=new(){Content="Match branch endpoint elevation to trunk",IsChecked=true,Margin=new(5)};
    readonly CheckBox autoFit=new(){Content="Automatically fit approach distances",IsChecked=true,Margin=new(5)};
    readonly CheckBox trimOverrun=new(){Content="Treat a short branch overrun as a T connection",IsChecked=true,Margin=new(5)};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new(8)};
    readonly RoadPreview preview=new();readonly Button apply=new(){Content="Apply network to Revit",Padding=new(16,8,16,8),Margin=new(5)};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(250)};
    JunctionDefinition draft=new();bool binding,closed;
    public JunctionDefinition? ResultDefinition { get; private set; }
    public Guid? DeleteId { get; private set; }
    public Guid? DrawBranchRoadId { get; private set; }
    public JunctionNetworkPlan? CurrentPlan { get; private set; }
    public int DisplayedPreviewMeshCount=>preview.DisplayedMeshCount;
    public string PreviewMessage=>preview.PreviewMessage;
    public JunctionEditor(IEnumerable<RoadDefinition> roads,IEnumerable<JunctionDefinition> junctions,Guid? mainId=null,Guid? branchId=null)
    {
        this.roads=roads.Select(RoadJson.Clone).ToList();saved=junctions.Select(RoadJson.Clone).ToList();Title="Road Designer — Intersections & branches";Width=1300;Height=850;MinWidth=1000;MinHeight=700;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel();Content=root;var footer=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);var buttons=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(buttons,Dock.Right);footer.Children.Add(buttons);footer.Children.Add(status);
        RoadEditor.Button(buttons,"Cancel",Close);buttons.Children.Add(apply);apply.Click+=(_,_)=>{
            if(!Rebuild())return;
            var id=JunctionNetwork.AttachBranch(draft,saved).Id;
            ResultDefinition=RoadJson.Clone(CurrentPlan!.Junctions.Single(j=>j.Definition.Id==id).Definition);
            DialogResult=true;
        };
        var panel=new StackPanel{Width=330,Margin=new(12)};var scroll=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};DockPanel.SetDock(scroll,Dock.Left);root.Children.Add(scroll);root.Children.Add(preview);
        Label("Saved intersections",existing);existing.ItemsSource=saved;existing.SelectionChanged+=(_,_)=>{if(!binding&&existing.SelectedItem is JunctionDefinition j)Load(j);};
        var bar=new WrapPanel();panel.Children.Add(bar);RoadEditor.Button(bar,"New connection",()=>Load(new(){
            Name=$"Intersection {saved.Count+1:00}",RoadAId=(main.SelectedItem as RoadDefinition)?.Id??Guid.Empty,Center=draft.Center}));
        RoadEditor.Button(bar,"Remove intersection",()=>{if(existing.SelectedItem is JunctionDefinition j){DeleteId=j.Id;DialogResult=true;}});
        Label("Name",name);Label("Geometry output for connected network",output);panel.Children.Add(new TextBlock{Text="EditableFloors: native road, curb and sidewalk slabs. DirectShape retains clean plan outlines.",TextWrapping=TextWrapping.Wrap,Margin=new(5)});Label("Main / first road",main);Label("Branch / second road",secondary);main.ItemsSource=this.roads;secondary.ItemsSource=this.roads;
        Label("Axis intersection or snapped endpoint",location);Label("Curb return radius (m)",radius);Label("Requested approach distance (m)",setback);panel.Children.Add(autoFit);panel.Children.Add(trimOverrun);Label("Endpoint snap tolerance (m)",snap);Label("Allowed centre elevation difference (m)",elevation);panel.Children.Add(match);
        RoadEditor.Button(panel,"Draw a new branch from the first road",()=>{if(main.SelectedItem is RoadDefinition road){DrawBranchRoadId=road.Id;DialogResult=true;}});
        panel.Children.Add(new TextBlock{Text="To add an arm to a saved intersection, choose New connection, select a connected road and the new branch, then select their shared intersection.",TextWrapping=TextWrapping.Wrap,Margin=new(8)});
        foreach(var box in new[]{name,radius,setback,snap,elevation})box.TextChanged+=(_,_)=>Queue();foreach(var check in new[]{match,autoFit,trimOverrun}){check.Checked+=(_,_)=>Queue();check.Unchecked+=(_,_)=>Queue();}main.SelectionChanged+=(_,_)=>ChangedRoads();secondary.SelectionChanged+=(_,_)=>ChangedRoads();location.SelectionChanged+=(_,_)=>Queue();output.SelectionChanged+=(_,_)=>Queue();preview.RefreshRequested+=()=>Rebuild();
        timer.Tick+=(_,_)=>{timer.Stop();if(!closed)Rebuild();};Closed+=(_,_)=>{closed=true;timer.Stop();};
        var selected=saved.FirstOrDefault(j=>(mainId==null||j.ContainsRoad(mainId.Value))&&(branchId==null||j.ContainsRoad(branchId.Value)));
        Load(selected??new(){Name=$"Intersection {saved.Count+1:00}",RoadAId=mainId??this.roads.FirstOrDefault()?.Id??Guid.Empty,RoadBId=branchId??this.roads.Skip(1).FirstOrDefault()?.Id??Guid.Empty});
        void Label(string text,Control control){panel.Children.Add(new TextBlock{Text=text,Margin=new(5)});control.Margin=new(5);control.MinHeight=26;panel.Children.Add(control);}
    }
    void Load(JunctionDefinition j)
    {
        binding=true;draft=RoadJson.Clone(j);existing.SelectedItem=saved.SingleOrDefault(s=>s.Id==j.Id);name.Text=j.Name;radius.Text=j.CurbRadius.ToString(CultureInfo.CurrentCulture);setback.Text=j.Setback.ToString(CultureInfo.CurrentCulture);snap.Text=j.EndpointSnap.ToString(CultureInfo.CurrentCulture);elevation.Text=j.MaximumElevationDifference.ToString(CultureInfo.CurrentCulture);match.IsChecked=j.MatchBranchElevation;autoFit.IsChecked=j.AutoFitApproaches;trimOverrun.IsChecked=j.TrimShortBranchOverrun;
        main.SelectedItem=roads.FirstOrDefault(r=>r.Id==j.RoadAId)??roads.FirstOrDefault();secondary.SelectedItem=roads.FirstOrDefault(r=>r.Id==j.RoadBId)??roads.FirstOrDefault(r=>r.Id!=(main.SelectedItem as RoadDefinition)?.Id);output.SelectedItem=j.OutputMode??(main.SelectedItem as RoadDefinition)?.GeometryMode??GeometryMode.EditableFloors;binding=false;ChangedRoads();
    }
    void Queue(){if(binding||closed)return;apply.IsEnabled=false;timer.Stop();timer.Start();}
    static double Number(TextBox box){if(!double.TryParse(box.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double value)||!double.IsFinite(value))throw new ArgumentException("Enter finite numeric settings using the current decimal separator.");return value;}
    void ChangedRoads()
    {
        if(binding)return;
        try{binding=true;var a=main.SelectedItem as RoadDefinition;var b=secondary.SelectedItem as RoadDefinition;var hits=a!=null&&b!=null?JunctionFinder.Find(a,b,Number(snap)):[];location.ItemsSource=hits;location.SelectedItem=hits.OrderBy(h=>(h.Center-draft.Center).Length).Cast<JunctionCandidate?>().FirstOrDefault();}
        catch(Exception ex){status.Text=ex.Message;location.ItemsSource=null;}
        finally{binding=false;}Queue();
    }
    public bool Rebuild()
    {
        try
        {
            if(main.SelectedItem is not RoadDefinition a||secondary.SelectedItem is not RoadDefinition b||a.Id==b.Id)throw new ArgumentException("Choose two different roads.");
            var previous=saved.SingleOrDefault(j=>j.Id==draft.Id);if(previous!=null&&!new HashSet<Guid>{previous.RoadAId,previous.RoadBId}.SetEquals(new[]{a.Id,b.Id}))throw new ArgumentException("Use New to connect a different road pair. Remove the old connection separately.");
            var hits=JunctionFinder.Find(a,b,Number(snap));if(hits.Count==0)throw new ArgumentException("No axis intersection or nearby endpoint was found. Draw/extend the branch to meet the trunk.");
            var selected=location.SelectedItem is JunctionCandidate chosen?hits.OrderBy(h=>(h.Center-chosen.Center).Length).First():hits.OrderBy(h=>(h.Center-draft.Center).Length).First();
            draft.Name=name.Text.Trim();draft.RoadAId=a.Id;draft.RoadBId=b.Id;draft.Center=selected.Center;draft.StationA=selected.StationA;draft.StationB=selected.StationB;draft.CurbRadius=Number(radius);draft.Setback=Number(setback);draft.EndpointSnap=Number(snap);draft.MaximumElevationDifference=Number(elevation);draft.MatchBranchElevation=match.IsChecked==true;draft.AutoFitApproaches=autoFit.IsChecked==true;draft.TrimShortBranchOverrun=trimOverrun.IsChecked==true;draft.OutputMode=output.SelectedItem is GeometryMode mode?mode:a.GeometryMode;
            var proposed=JunctionNetwork.AttachBranch(draft,saved);
            var definitions=saved.Where(j=>j.Id!=proposed.Id).Append(proposed);
            CurrentPlan=JunctionNetwork.Build(roads,definitions,proposed.ConnectedRoadIds());
            var current=CurrentPlan.Junctions.Single(j=>j.Definition.Id==proposed.Id);
            var center=current.Definition.Center;
            var scene=new List<ComponentMesh>();foreach(var road in CurrentPlan.Roads)foreach(var mesh in CorridorBuilder.Build(road))scene.Add(Translate(mesh,road.Origin.XY-center));foreach(var junction in CurrentPlan.Junctions)foreach(var mesh in junction.Meshes)scene.Add(Translate(mesh,junction.Definition.Center-center));
            preview.ShowScene(scene,new(0,0,(a.Profile.ElevationAt(selected.StationA)+b.Profile.ElevationAt(selected.StationB))/2),Math.Max(35,current.EffectiveSetback*3.1));
            string attachment=proposed.Id==draft.Id?"":$"Adding a branch to {proposed.Name} with its saved settings. ";
            status.Text=$"{attachment}{current.Kind} · Max pavement slope {current.MaximumSurfaceSlopePercent:F2}%{(current.MaximumSurfaceSlopePercent>12?" — STEEP SURFACE WARNING":"")} · {CurrentPlan.Roads.Count} road(s), {CurrentPlan.Junctions.Count} intersection(s). {string.Join(" ",current.Definition.DesignNotes)}";apply.IsEnabled=true;return true;
        }
        catch(Exception ex){CurrentPlan=null;status.Text=ex.Message;ShowContext(ex.Message);apply.IsEnabled=false;return false;}
    }
    void ShowContext(string error)
    {
        try
        {
            var selected=new[]{main.SelectedItem as RoadDefinition,secondary.SelectedItem as RoadDefinition}.OfType<RoadDefinition>().DistinctBy(r=>r.Id).ToList();if(selected.Count==0){preview.Clear(error);return;}
            V2 focus=draft.Center;if(focus==default)focus=selected[0].Alignment.At(selected[0].Length/2).Point+selected[0].Origin.XY;
            var scene=new List<ComponentMesh>();foreach(var road in selected)foreach(var mesh in CorridorBuilder.Build(road))scene.Add(Translate(mesh,road.Origin.XY-focus));
            preview.ShowScene(scene,new(0,0,selected.Average(r=>r.Profile.ElevationAt(r.Length/2))),Math.Max(50,draft.Setback*3.1));preview.SetNotice("ROAD CONTEXT ONLY — Junction not yet valid: "+error,true);
        }
        catch(Exception contextError){preview.Clear(error+" | Road context: "+contextError.Message);}
    }
    public static ComponentMesh Translate(ComponentMesh mesh,V2 shift)
    {var copy=new ComponentMesh{Component=mesh.Component,ComponentId=mesh.ComponentId,SourceComponentIds=mesh.SourceComponentIds.ToList(),StartSectionIndices=mesh.StartSectionIndices.ToList(),EndSectionIndices=mesh.EndSectionIndices.ToList(),Type=mesh.Type,Thickness=mesh.Thickness,HasVariableThickness=mesh.HasVariableThickness,Material=mesh.Material,Start=mesh.Start,End=mesh.End,SurfaceArea=mesh.SurfaceArea,PatchTopVertexCount=mesh.PatchTopVertexCount,PatchBoundary=mesh.PatchBoundary.ToList()};copy.Vertices.AddRange(mesh.Vertices.Select(p=>p+new V3(shift.X,shift.Y,0)));copy.Faces.AddRange(mesh.Faces);return copy;}
}
