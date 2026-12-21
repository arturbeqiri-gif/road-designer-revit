using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.VerticalProfile;
using RoadDesigner.UI.ViewModels;
using RoadDesigner.UI.ProfileEditor;
using RoadDesigner.UI.Controls;
using RoadDesigner.UI.Services;

namespace RoadDesigner.UI.Views;

public sealed class RoadEditor:Window
{
    public RoadEditorViewModel Model { get; }
    public bool Generate { get; private set; }
    public bool ReplaceAlignment { get; private set; }
    public Guid? DeleteIntersection {get;private set;}
    public HashSet<Guid> EditedNeighbors {get;}=[];
    readonly bool libraryOnly;
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new(10),Foreground=Brushes.DarkSlateGray};
    readonly DataGrid lines=Grid();
    readonly DataGrid controls=Grid();
    readonly ComboBox stations=new(){Width=110,IsEditable=true,Margin=new(4)};
    readonly DataGrid profile=Grid(),left=Grid(),right=Grid();
    readonly ProfilePlot plot;
    readonly TerrainSurface? surface;
    readonly SectionPlot section;
    readonly RoadPreview preview=new();
    readonly IReadOnlyList<TerrainTriangle> terrain;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(250)};
    readonly SectionLibrary library=new();
    readonly ComboBox presets=new(){MinWidth=200,Margin=new(5),DisplayMemberPath="Name"};
    readonly ParkingPanel? parking;
    List<ProfileRow> rows=[];
    bool closed;

    public RoadEditor(RoadDefinition road,string tab="Profile",bool libraryOnly=false,IReadOnlyList<TerrainTriangle>? terrain=null,IReadOnlyList<RoadDefinition>? neighbors=null,IReadOnlyList<JunctionDefinition>? junctions=null,TerrainSurface? surface=null)
    {
        this.surface=surface;this.libraryOnly=libraryOnly;this.terrain=terrain??[];Model=new(road);DataContext=Model;
        Title=libraryOnly?"Road Designer — Section library":"Road Designer — "+road.Name;Width=1250;Height=850;MinWidth=950;MinHeight=700;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=new SolidColorBrush(Color.FromRgb(243,246,249));
        var root=new DockPanel();Content=root;var footer=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);footer.Children.Add(status);
        Button(actions,libraryOnly?"Close":"Cancel",Close);
        if(!libraryOnly){Button(actions,"Save definition",()=>Finish(false));Button(actions,"Apply to Revit",()=>Finish(true));}
        var tabs=new TabControl{Margin=new(10)};root.Children.Add(tabs);
        plot=new ProfilePlot(Model){MinHeight=230,Margin=new(8),ClipToBounds=true};section=new SectionPlot(Model){Surface=libraryOnly?null:surface,Height=210,Margin=new(8),ClipToBounds=true};plot.Error+=text=>status.Text=text;
        var roads=neighbors??[];
        plot.Roads=roads;preview.Plan.Roads=roads;preview.Plan.Junctions=junctions??[];
        var saved=roads.Where(r=>r.Id!=road.Id).Append(road).ToDictionary(r=>r.Id);
        var patches=new List<(Guid,V2,List<ComponentMesh>)>();
        foreach(var j in preview.Plan.Junctions){
            var ids=j.ConnectedRoadIds();
            if(!ids.All(saved.ContainsKey))continue;
            // A draft can invalidate a saved fit. Keep the stored intersection selectable for removal.
            try{var patch=JunctionBuilder.Build(j,ids.ToDictionary(id=>id,id=>RoadJson.Clone(saved[id])));patches.Add((j.Id,patch.Definition.Center,patch.Meshes));}
            catch(ArgumentException){}
        }
        preview.Plan.Patches=patches;
        plot.Edited+=()=>Safe(()=>{if(rows.Count!=Model.Road.Profile.Points.Count){if(!CommitEdits())return;BindProfile();}QueueVisuals();});
        if(!libraryOnly)
        {
            var alignment=new StackPanel{Margin=new(20)};
            Field(alignment,"Road name","Road.Name");Field(alignment,"Starting station (m)","Road.StartingStation");Field(alignment,"Sampling interval (m)","Road.Sampling.Interval");
            alignment.Children.Add(new TextBlock{Text=$"Alignment: {road.Length:F3} m. Edits remain a draft until Save definition or Apply to Revit.",Margin=new(8)});
            alignment.Children.Add(new TextBlock{Text="Geometry output",Margin=new(5)});var mode=new ComboBox{ItemsSource=Enum.GetValues<GeometryMode>(),Width=300,Margin=new(5),HorizontalAlignment=HorizontalAlignment.Left};mode.SetBinding(ComboBox.SelectedItemProperty,new Binding("Road.GeometryMode"){Mode=BindingMode.TwoWay});alignment.Children.Add(mode);
            alignment.Children.Add(new TextBlock{Text="EditableFloors: native slabs for the road, curbs and sidewalks. Difficult spans may use multiple Floors. Markings are separate solids. DirectShape: closed solids with clean plan outlines. Mode changes apply only when you press Apply to Revit.",Margin=new(5),TextWrapping=TextWrapping.Wrap});
            Button(alignment,"Draw / pick a replacement alignment",()=>{if(!CommitEdits())return;ReplaceAlignment=true;DialogResult=true;});
            Button(alignment,"Reverse alignment and profile",()=>Change(()=>{
                var r=Model.Road;
                foreach(var p in r.Controls){p.Station=r.Length-p.Station;p.Left=!p.Left;(p.Before,p.After)=(p.After,p.Before);}
                foreach(var line in r.Markings){line.Phase=line.Dash-line.Phase-(line.End-line.Start);(line.Start,line.End)=(r.Length-line.End,r.Length-line.Start);line.Offset=-line.Offset;}
                foreach(var zone in r.ParkingZones){
                    (zone.Start,zone.End)=(r.Length-zone.End,r.Length-zone.Start);
                    zone.Left=!zone.Left;zone.ReverseAngle=!zone.ReverseAngle;
                }
                r.Alignment.Reverse();foreach(var p in r.Profile.Points)p.Station=r.Length-p.Station;r.Profile.Points.Reverse();
                foreach(var p in r.Ground)p.Station=r.Length-p.Station;r.Ground.Reverse();(r.Section.Left,r.Section.Right)=(r.Section.Right,r.Section.Left);
            }));
            Button(alignment,"Allow regeneration of protected components",()=>Change(()=>Model.Road.PreservedComponentIds.Clear()));
            tabs.Items.Add(new TabItem{Header="Alignment & output",Content=alignment});
            var pp=new DockPanel();var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Top);pp.Children.Add(bar);
            Button(bar,"Add point",()=>Change(()=>{double s=(profile.SelectedItem as ProfileRow)?.Station+10??Model.Road.Length/2;s=Math.Clamp(s,0.01,Model.Road.Length-0.01);if(Model.Road.Profile.Points.Any(p=>Math.Abs(p.Station-s)<0.01))throw new ArgumentException("A point already exists at this station. Double-click elsewhere in the graph.");var p=new ProfilePoint{Station=s,Elevation=Model.Road.Profile.ElevationAt(s)};Model.Road.Profile.Points.Add(p);Model.Road.Profile.Points.Sort((a,b)=>a.Station.CompareTo(b.Station));}));
            Button(bar,"Delete point",()=>Change(()=>{var p=(profile.SelectedItem as ProfileRow)?.Point??plot.SelectedPoint;if(p==null)return;if(p==Model.Road.Profile.Points[0]||p==Model.Road.Profile.Points[^1])throw new ArgumentException("End points cannot be deleted.");Model.Road.Profile.Points.Remove(p);}));
            Button(bar,"Add / edit vertical curve",EditCurve);
            Button(bar,"Smooth all PVIs",()=>Change(()=>{var points=Model.Road.Profile.Points;for(int i=1;i<points.Count-1;i++)points[i].CurveLength=Math.Min(20,0.8*Math.Min(points[i].Station-points[i-1].Station,points[i+1].Station-points[i].Station));}));
            Button(bar,"Undo",()=>Restore(false));Button(bar,"Redo",()=>Restore(true));Button(bar,"Fit",plot.Fit);
            bar.Children.Add(new TextBlock{Text="Wheel: zoom · Middle drag: pan · Double-click: add",VerticalAlignment=VerticalAlignment.Center,Margin=new(8)});
            foreach(var (h,p) in new[]{("Station m","Station"),("Ground m","ExistingElevation"),("Design m","Elevation"),("Outgoing grade %","Gradient"),("Vertical curve length m","CurveLength")})profile.Columns.Add(new DataGridTextColumn{Header=h,IsReadOnly=p=="ExistingElevation",Binding=Bind(p,p=="ExistingElevation"),Width=new(1,DataGridLengthUnitType.Star)});
            Hook(profile);profile.Height=210;DockPanel.SetDock(profile,Dock.Bottom);pp.Children.Add(profile);pp.Children.Add(plot);tabs.Items.Add(new TabItem{Header="Vertical profile",Content=pp});
        }
        var sp=new DockPanel();var sectionBar=new WrapPanel();DockPanel.SetDock(sectionBar,Dock.Top);sp.Children.Add(sectionBar);
        sectionBar.Children.Add(presets);Button(sectionBar,"Use selected section",()=>Change(()=>{if(presets.SelectedItem is not SectionPreset p)return;Model.Road.Section=RoadJson.Clone(p.Section);Model.Road.SectionName=p.Name;}));
        var name=new TextBox{Width=200,Margin=new(5),VerticalContentAlignment=VerticalAlignment.Center};name.SetBinding(TextBox.TextProperty,new Binding("Road.SectionName"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.LostFocus});sectionBar.Children.Add(name);
        Button(sectionBar,"Save section to library",()=>Safe(()=>{if(!CommitEdits())return;library.Save(Model.Road.SectionName,Model.Road.Section);LoadPresets();status.Text="Section saved. Existing roads keep their own copies.";}));
        Button(sectionBar,"Import section JSON",()=>Safe(()=>
        {
            if(!CommitEdits())return;var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Road section|*.json"};if(dialog.ShowDialog(this)!=true)return;
            string json=System.IO.File.ReadAllText(dialog.FileName);using var document=System.Text.Json.JsonDocument.Parse(json);
            var preset=document.RootElement.TryGetProperty("Section",out _)?RoadJson.Read<SectionPreset>(json):new SectionPreset{Name=System.IO.Path.GetFileNameWithoutExtension(dialog.FileName),Section=RoadJson.Read<TypicalSection>(json)};
            if(preset.Version!=1)throw new ArgumentException("Unsupported section preset version.");preset.Section.Validate();Change(()=>{Model.Road.Section=RoadJson.Clone(preset.Section);Model.Road.SectionName=preset.Name;});
        }));
        Button(sectionBar,"Mirror left → right",()=>Change(()=>{Model.Road.Section.Right=RoadJson.Clone(Model.Road.Section.Left);foreach(var c in Model.Road.Section.Right)c.Id=Guid.NewGuid();}));
        Button(sectionBar,"Undo",()=>Restore(false));Button(sectionBar,"Redo",()=>Restore(true));
        DockPanel.SetDock(section,Dock.Top);sp.Children.Add(section);var grids=new System.Windows.Controls.Grid();grids.ColumnDefinitions.Add(new());grids.ColumnDefinitions.Add(new());sp.Children.Add(grids);AddSectionGrid(grids,left,true);AddSectionGrid(grids,right,false);tabs.Items.Add(new TabItem{Header="Section library & editor",Content=sp});
        if(!libraryOnly)
        {
            parking=new ParkingPanel(Model,roads,junctions??[]);
            var parkingTab=new TabItem{Header="Parking",Content=parking};
            var work=new DockPanel();
            var selection=new WrapPanel{Visibility=Visibility.Collapsed};
            DockPanel.SetDock(selection,Dock.Top);work.Children.Add(selection);
            var selectedName=new TextBlock{Margin=new(8),VerticalAlignment=VerticalAlignment.Center};
            selection.Children.Add(selectedName);
            JunctionDefinition? selectedJunction=null;
            preview.Plan.JunctionPicked+=id=>{
                selectedJunction=preview.Plan.Junctions.Single(j=>j.Id==id);
                selectedName.Text=selectedJunction.Name+"   ·   Removal saves pending edits and restores both roads.";
                selection.Visibility=Visibility.Visible;
            };
            Button(selection,"Remove intersection",()=>{
                if(selectedJunction==null||!CommitEdits())return;
                Model.Road.Validate();DeleteIntersection=selectedJunction.Id;DialogResult=true;
            });
            Button(selection,"Keep intersection",()=>{selectedJunction=null;selection.Visibility=Visibility.Collapsed;});
            var bar=new WrapPanel();
            DockPanel.SetDock(bar,Dock.Top);work.Children.Add(bar);
            bar.Children.Add(new TextBlock{Text="Spacing m",VerticalAlignment=VerticalAlignment.Center});
            var spacing=new TextBox{Width=60,Margin=new(4)};
            spacing.SetBinding(TextBox.TextProperty,Bind("Road.Spacing"));bar.Children.Add(spacing);
            Button(bar,"Refresh stations",()=>Change(()=>{}));
            Button(bar,"Parking",()=>{if(CommitEdits())tabs.SelectedItem=parkingTab;});
            bar.Children.Add(stations);
            preview.StationPicked+=(id,d)=>{
                if(!CommitEdits())return;
                if(id==Model.Road.Id)stations.Text=d.ToString();
                Safe(()=>{
                    var owner=id==Model.Road.Id?Model.Road:roads.Single(r=>r.Id==id);
                    var dialog=new StationEditor(owner,d,roads.Where(r=>r.Id!=Model.Road.Id).Append(Model.Road),surface){Owner=this};
                    if(dialog.ShowDialog()!=true)return;
                    if(id==Model.Road.Id)Change(()=>Model.Road.Controls=dialog.Result);
                    else{owner.Controls=dialog.Result;owner.NeedsUpdate=true;EditedNeighbors.Add(id);preview.Plan.InvalidateRoad(id);QueueVisuals();}
                    if(dialog.ApplyRequested)Finish(true);
                });
                if(closed||id!=Model.Road.Id)return;
                controls.SelectedItem=Model.Road.Controls.FirstOrDefault(p=>Math.Abs(p.Station-d)<.001);
                if(controls.SelectedItem!=null)controls.ScrollIntoView(controls.SelectedItem);
            };
            var side=new CheckBox{Content="Left (off = right)",VerticalAlignment=VerticalAlignment.Center};
            bar.Children.Add(side);
            foreach(bool drive in new[]{false,true})
                Button(bar,drive?"+ Driveway":"+ Slope",()=>Change(()=>{
                    double d=double.Parse(stations.Text);
                    var p=new LocalSection{Station=d,Left=side.IsChecked==true,Driveway=drive,Before=drive?1:20,After=drive?1:20};
                    Model.Road.Controls.Add(p);
                }));
            Button(bar,"Remove selected",()=>Change(()=>{if(controls.SelectedItem is LocalSection p)Model.Road.Controls.Remove(p);}));
            foreach(string key in new[]{"Station","Slope","Before","After","Width","Rise"})
                controls.Columns.Add(new DataGridTextColumn{Header=key+(key=="Slope"?" %":" m"),Binding=Bind(key)});
            foreach(string key in new[]{"Left","Driveway","Smooth"})
                controls.Columns.Add(new DataGridCheckBoxColumn{Header=key,Binding=Bind(key)});
            Hook(controls);controls.Height=145;DockPanel.SetDock(controls,Dock.Bottom);work.Children.Add(controls);
            work.Children.Add(preview);
            tabs.Items.Add(new TabItem{Header="Plan / 3D preview",Content=work});
            var paint=new DockPanel();
            var toolbar=new WrapPanel();
            DockPanel.SetDock(toolbar,Dock.Top);paint.Children.Add(toolbar);
            Button(toolbar,"Add white line",()=>Change(()=>Model.Road.Markings.Add(new(){End=Model.Road.Length})));
            Button(toolbar,"Zebra at station",()=>Change(()=>{
                var road=Model.Road;double start=double.Parse(stations.Text);
                double Lane(List<SectionComponent> side)=>side.TakeWhile(c=>c.Type==ComponentType.TrafficLane).Sum(c=>c.Width);
                double l=Lane(road.Section.Left),r=Lane(road.Section.Right);
                road.Markings.Add(new(){Start=start,End=Math.Min(start+3,road.Length),Width=l+r-.2,Offset=(l-r)/2,Dash=.45,Gap=.45,Style=Pattern.Zebra});
            }));
            Button(toolbar,"Split at station",()=>Change(()=>{
                if(lines.SelectedItem is not Marking m)return;
                double d=double.Parse(stations.Text);
                if(d<=m.Start+.05||d>=m.End-.05)throw new ArgumentException("Select an interior station in Plan / 3D.");
                var next=RoadJson.Clone(m);next.Id=Guid.NewGuid();next.Phase+=d-m.Start;next.Start=d;m.End=d;
                Model.Road.Markings.Add(next);
            }));
            Button(toolbar,"Remove",()=>Change(()=>{if(lines.SelectedItem is Marking m)Model.Road.Markings.Remove(m);}));
            toolbar.Children.Add(new TextBlock{Text="Metres from axis start. Set station in Plan / 3D. Positive offset = left.",VerticalAlignment=VerticalAlignment.Center});
            lines.Columns.Add(new DataGridComboBoxColumn{Header="Style",ItemsSource=Enum.GetValues<Pattern>(),SelectedItemBinding=Bind("Style")});
            foreach(string key in new[]{"Start","End","Offset","Width","Dash","Gap","Phase","Material"})
                lines.Columns.Add(new DataGridTextColumn{Header=key,Binding=Bind(key)});
            Hook(lines);paint.Children.Add(lines);
            tabs.Items.Add(new TabItem{Header="Markings",Content=paint});
            tabs.Items.Add(parkingTab);
            tabs.SelectionChanged+=(_,e)=>{
                if(ReferenceEquals(e.Source,tabs)&&tabs.SelectedItem==parkingTab)parking.Open();
            };
        }
        tabs.SelectedIndex=libraryOnly?0:tab=="Section"?2:tab=="Alignment"?0:tab=="Preview"?3:tab=="Parking"?5:1;
        timer.Tick+=(_,_)=>{timer.Stop();if(!closed)Safe(UpdateVisuals);};
        Closed+=(_,_)=>{closed=true;timer.Stop();};
        BindAll();Safe(LoadPresets);UpdateVisuals();
    }
    static DataGrid Grid()=>new(){AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,Margin=new(6),SelectionMode=DataGridSelectionMode.Single};
    static Binding Bind(string path,bool readOnly=false)=>new(path){Mode=readOnly?BindingMode.OneWay:BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.LostFocus,ValidatesOnExceptions=true,NotifyOnValidationError=true};
    void Hook(DataGrid grid){grid.BeginningEdit+=(_,_)=>Safe(Model.Checkpoint);grid.CellEditEnding+=(_,_)=>QueueVisuals();grid.RowEditEnding+=(_,_)=>QueueVisuals();}
    void AddSectionGrid(System.Windows.Controls.Grid parent,DataGrid grid,bool isLeft)
    {
        var panel=new DockPanel{Margin=new(5)};System.Windows.Controls.Grid.SetColumn(panel,isLeft?0:1);parent.Children.Add(panel);var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Top);panel.Children.Add(bar);
        List<SectionComponent> Components()=>isLeft?Model.Road.Section.Left:Model.Road.Section.Right;
        Button(bar,isLeft?"Add left":"Add right",()=>Change(()=>Components().Add(new())));
        Button(bar,"Remove",()=>Change(()=>{if(grid.SelectedItem is SectionComponent c)Components().Remove(c);}));
        Button(bar,"+ Gutter",()=>Change(()=>Site.Insert(Components(),true)));
        Button(bar,"+ Green after curb",()=>Change(()=>Site.Insert(Components(),false)));
        Button(bar,"+ Green after walk",()=>Change(()=>Site.Insert(Components(),false,true)));
        foreach(int delta in new[]{-1,1})Button(bar,delta<0?"Move in":"Move out",()=>Change(()=>{if(grid.SelectedItem is not SectionComponent c)return;var list=Components();int i=list.IndexOf(c),n=i+delta;if(n>=0&&n<list.Count){list.RemoveAt(i);list.Insert(n,c);}}));
        grid.Columns.Add(new DataGridComboBoxColumn{Header="Component",ItemsSource=Enum.GetValues<ComponentType>().Where(t=>t is not (ComponentType.Marking or ComponentType.Parking)),SelectedItemBinding=Bind("Type")});
        foreach(var (h,p) in new[]{("Width m","Width"),("Slope %","SlopePercent"),("Rise m","ElevationOffset"),("Thickness m","Thickness"),("Material","Material")})grid.Columns.Add(new DataGridTextColumn{Header=h,Binding=Bind(p)});
        Hook(grid);panel.Children.Add(grid);
    }
    void LoadPresets(){presets.ItemsSource=library.Load();presets.SelectedIndex=0;}
    void BindProfile(){var point=(profile.SelectedItem as ProfileRow)?.Point;if(surface!=null)plot.Ground=ProfileGround.Along(surface,Model.Road);rows=Model.Road.Profile.Points.Select(p=>new ProfileRow(Model.Road,p,plot.Ground)).ToList();profile.ItemsSource=rows;profile.SelectedItem=rows.FirstOrDefault(r=>r.Point==point);}
    void BindAll(){Model.Rebind();BindProfile();left.ItemsSource=Model.Road.Section.Left;right.ItemsSource=Model.Road.Section.Right;
        lines.ItemsSource=null;lines.ItemsSource=Model.Road.Markings;
        controls.ItemsSource=null;controls.ItemsSource=Model.Road.Controls;
        left.Items.Refresh();right.Items.Refresh();
        var r=Model.Road;
        if(!libraryOnly&&r.Spacing>=.1&&r.Length/r.Spacing<=10000){
            var previous=stations.Text;
            stations.ItemsSource=Enumerable.Range(0,(int)Math.Ceiling(r.Length/r.Spacing)).Select(i=>i*r.Spacing).Append(r.Length).ToArray();
            stations.Text=previous.Length==0?"0":previous;
        }
    }
    public void QueueVisuals(){if(closed)return;timer.Stop();timer.Start();}
    // IMPORTANT: no Items.Refresh, collection replacement or row commits in this path.
    public void UpdateVisuals()
    {
        Model.Changed();var editing=(profile.Items as System.ComponentModel.IEditableCollectionView)?.CurrentEditItem;foreach(var row in rows)if(!ReferenceEquals(row,editing))row.Notify();plot.InvalidateVisual();section.InvalidateVisual();
        try{Model.Road.Validate();status.Text=libraryOnly?"Edit a section and save it to the local library.":Model.Road.MaximumGradient>12?"Warning: road gradient exceeds 12%.":"Draft — model geometry changes only with Apply to Revit.";if(!libraryOnly)preview.Update(Model.Road,string.IsNullOrEmpty(Model.Road.TerrainUniqueId)?Array.Empty<TerrainTriangle>():terrain);}
        catch(Exception ex){status.Text=ex.Message;}
    }
    public bool CommitEdits()
    {
        foreach(var grid in new[]{profile,left,right,controls,lines})if(!grid.CommitEdit(DataGridEditingUnit.Cell,true)||!grid.CommitEdit(DataGridEditingUnit.Row,true)){status.Text="Finish or cancel the current cell edit first.";return false;}
        if(HasErrors(this)){status.Text="Correct invalid numeric entries before continuing.";return false;}return true;
    }
    void Change(Action action)=>Safe(()=>{if(!CommitEdits())return;Model.Checkpoint();action();BindAll();QueueVisuals();});
    void Restore(bool redo)=>Safe(()=>{if(!CommitEdits())return;if(redo)Model.Redo();else Model.Undo();BindAll();QueueVisuals();});
    void EditCurve()=>Safe(()=>
    {
        if(!CommitEdits())return;var p=(profile.SelectedItem as ProfileRow)?.Point??plot.SelectedPoint;
        if(p==null||p==Model.Road.Profile.Points[0]||p==Model.Road.Profile.Points[^1])throw new ArgumentException("Select an interior profile point in the table or graph first.");
        double? length=NumberDialog.Ask(this,"Vertical curve","Parabolic curve length (m), 0 removes curve",p.CurveLength>0?p.CurveLength:20);
        if(length==null)return;var candidate=RoadJson.Clone(Model.Road.Profile);candidate.Points[Model.Road.Profile.Points.IndexOf(p)].CurveLength=length.Value;candidate.Validate(Model.Road.Length);
        Model.Checkpoint();p.CurveLength=length.Value;QueueVisuals();
    });
    void Finish(bool generate)=>Safe(()=>{
        if(!CommitEdits())return;
        if(parking!=null&&!parking.CommitPending()){status.Text=parking.Message;return;}
        Model.Road.Validate();Generate=generate;DialogResult=true;
    });
    static bool HasErrors(DependencyObject root){if(Validation.GetHasError(root))return true;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)if(HasErrors(VisualTreeHelper.GetChild(root,i)))return true;return false;}
    void Safe(Action action){try{action();}catch(Exception ex){status.Text=ex.Message;}}
    static void Field(Panel panel,string label,string path){panel.Children.Add(new TextBlock{Text=label,Margin=new(5)});var text=new TextBox{Width=300,Margin=new(5),HorizontalAlignment=HorizontalAlignment.Left};text.SetBinding(TextBox.TextProperty,Bind(path));panel.Children.Add(text);}
    public static void Button(Panel panel,string label,Action action){var button=new Button{Content=label,Padding=new(12,6,12,6),Margin=new(4)};button.Click+=(_,_)=>{try{action();}catch(Exception ex){MessageBox.Show(Window.GetWindow(button),ex.Message,"Road Designer",MessageBoxButton.OK,MessageBoxImage.Warning);}};panel.Children.Add(button);}
}

public static class NumberDialog
{
    public static double? Ask(Window? owner,string title,string prompt,double initial)
    {
        var window=new Window{Title=title,Width=440,Height=180,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Owner=owner};var panel=new StackPanel{Margin=new(15)};window.Content=panel;panel.Children.Add(new TextBlock{Text=prompt,TextWrapping=TextWrapping.Wrap});var value=new TextBox{Text=initial.ToString(System.Globalization.CultureInfo.CurrentCulture),Margin=new(5)};panel.Children.Add(value);double result=0;
        RoadEditor.Button(panel,"OK",()=>{if(double.TryParse(value.Text,out result)&&double.IsFinite(result))window.DialogResult=true;else MessageBox.Show(window,"Enter a finite number.");});return window.ShowDialog()==true?result:null;
    }
}
