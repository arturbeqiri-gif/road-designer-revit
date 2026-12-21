using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.UI.Controls;
using RoadDesigner.UI.ViewModels;

namespace RoadDesigner.UI.Views;

internal sealed class ParkingPanel : DockPanel
{
    sealed record ZoneRow(Guid Id,string Label);
    sealed record ParkedDraft(ParkingZone Zone,int Side,ParkingLayout Layout,bool ByCount,bool Reverse,bool Markings,
        Dictionary<string,string> Values);

    RoadEditorViewModel model;
    readonly Dictionary<Guid,RoadEditorViewModel> networkModels=[];
    readonly HashSet<Guid> editedRoads=[];
    readonly Dictionary<Guid,ParkedDraft> drafts=[];
    readonly ComboBox roadPicker=new(){DisplayMemberPath="Name",Margin=new(4)};
    readonly CheckBox byCount=new(){Content="Set end from stall count",Margin=new(4)};
    readonly Button? addButton;
    readonly TechnicalPlan plan=new(){FitActiveRoad=true,MinWidth=300};
    readonly ListBox zones=new(){DisplayMemberPath=nameof(ZoneRow.Label),Height=105,Margin=new(4)};
    readonly StackPanel fields=new();
    readonly ComboBox side=new(){ItemsSource=new[]{"Left","Right"}};
    readonly ComboBox layout=new(){ItemsSource=Enum.GetValues<ParkingLayout>()};
    readonly CheckBox reverse=new(){Content="Reverse angled stalls",Margin=new(4)};
    readonly CheckBox markings=new(){Content="Mark individual stalls",Margin=new(4)};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new(5)};
    readonly Dictionary<string,TextBox> numbers=new();
    readonly DispatcherTimer refresh=new(){Interval=TimeSpan.FromMilliseconds(250)};
    ParkingZone? editing;
    V2 sceneOrigin;
    double? firstPick;
    bool loading,dirty,contextReady,picking,roadSelected=true;
    public string Message=>status.Text;
    public bool HasParkedDrafts=>drafts.Count>0;
    public List<RoadDefinition> EditedRoads=>editedRoads.Select(id=>networkModels[id].Road).ToList();

    public ParkingPanel(RoadEditorViewModel model,IReadOnlyList<RoadDefinition> roads,IReadOnlyList<JunctionDefinition> junctions,bool showNetwork=false)
    {
        this.model=model;
        sceneOrigin=model.Road.Origin.XY;
        plan.Roads=roads;plan.Junctions=junctions;
        plan.ParkingPicked+=id=>{
            var match=zones.Items.OfType<ZoneRow>().FirstOrDefault(z=>z.Id==id);
            if(match!=null)zones.SelectedItem=match;
        };
        var sidebar=new StackPanel{Margin=new(12),Width=290};
        var scroll=new ScrollViewer{Content=sidebar,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        SetDock(scroll,Dock.Left);Children.Add(scroll);
        var drawing=new DockPanel();
        var viewBar=new WrapPanel();SetDock(viewBar,Dock.Top);drawing.Children.Add(viewBar);
        RoadEditor.Button(viewBar,"Fit view",plan.Fit);
        drawing.Children.Add(plan);Children.Add(drawing);
        if(showNetwork){
            roadSelected=false;plan.FitActiveRoad=false;
            networkModels[model.Road.Id]=model;
            foreach(var road in roads)networkModels.TryAdd(road.Id,new(road));
            plan.Roads=networkModels.Values.Select(x=>x.Road).ToList();
            sidebar.Children.Add(new TextBlock{Text="Working segment",Margin=new(4)});
            roadPicker.ItemsSource=networkModels.Values.Select(x=>x.Road).ToList();
            roadPicker.SelectionChanged+=(_,_)=>{
                if(!loading&&roadPicker.SelectedItem is RoadDefinition road)SelectRoad(road.Id);
            };
            sidebar.Children.Add(roadPicker);
        }
        sidebar.Children.Add(zones);
        var actions=new WrapPanel();sidebar.Children.Add(actions);
        RoadEditor.Button(actions,"+ Add parking zone",Add);
        addButton=actions.Children.OfType<Button>().Single();
        addButton.IsEnabled=roadSelected;
        RoadEditor.Button(actions,"Remove zone",Remove);
        sidebar.Children.Add(status);sidebar.Children.Add(fields);
        Field("Road side",side);Field("Layout",layout);
        fields.Children.Add(byCount);
        foreach(var label in new[]{"Start station (m)","Stall count","End station (m)","Stall length (m)","Stall width (m)",
            "Angle from road (°)","Taper at each end (m)","Maneuver strip (m)","Cross slope (%)"})
        {
            var box=new TextBox();numbers.Add(label,box);Field(label,box);
            box.TextChanged+=(_,_)=>Changed();
        }
        fields.Children.Add(reverse);fields.Children.Add(markings);
        var fieldActions=new WrapPanel();fields.Children.Add(fieldActions);
        RoadEditor.Button(fieldActions,"Pick stations in plan",PickStations);
        RoadEditor.Button(fieldActions,"Update zone",()=>CommitPending());
        RoadEditor.Button(fieldActions,"Revert draft",()=>{
            var saved=model.Road.ParkingZones.FirstOrDefault(z=>z.Id==editing?.Id);
            LoadZone(saved);Reload();
        });
        foreach(var combo in new[]{side,layout})combo.SelectionChanged+=(_,_)=>Changed();
        foreach(var check in new[]{reverse,markings,byCount}){check.Checked+=(_,_)=>Changed();check.Unchecked+=(_,_)=>Changed();}
        zones.SelectionChanged+=(_,_)=>{
            if(loading)return;
            var selected=(zones.SelectedItem as ZoneRow)?.Id;
            if(!CommitPending()){BindList(editing?.Id);return;}
            LoadZone(model.Road.ParkingZones.FirstOrDefault(z=>z.Id==selected));
            BindList(selected);Render(false);
        };
        refresh.Tick+=(_,_)=>{refresh.Stop();Render(false);};
        Unloaded+=(_,_)=>refresh.Stop();
        LoadZone(null);
    }

    public void Open()
    {
        if(!contextReady){
            contextReady=true;
            try{
                var road=model.Road;
                var network=JunctionNetwork.Build(plan.Roads.Where(r=>r.Id!=road.Id).Append(road),plan.Junctions,
                    networkModels.Count==0?[road.Id]:networkModels.Keys);
                plan.Patches=network.Junctions.Select(p=>(p.Definition.Id,p.Definition.Center,p.Meshes)).ToList();
            }catch(ArgumentException){}
        }
        Reload();
    }

    public void Reload()
    {
        if(!contextReady)return;
        if(!roadSelected){LoadZone(null);Render(false);return;}
        if(!dirty){
            var selected=model.Road.ParkingZones.FirstOrDefault(z=>z.Id==editing?.Id)??model.Road.ParkingZones.FirstOrDefault();
            BindList(selected?.Id);LoadZone(selected);
        }
        Render(false);
    }

    public bool CommitPending()
    {
        if(picking){status.Text="Finish choosing the parking stations or revert the draft.";return false;}
        return !dirty||Render(true);
    }

    void Add()
    {
        if(!roadSelected||!CommitPending())return;
        LoadZone(new ParkingZone{End=Math.Min(20,model.Road.Length),RequestedStalls=networkModels.Count>0?3:null});
        BindList(null);
        dirty=true;PickStations();
    }

    void Remove()
    {
        if(editing==null)return;
        var road=model.Road;
        if(road.ParkingZones.Any(z=>z.Id==editing.Id)){
            model.Checkpoint();road.ParkingZones.RemoveAll(z=>z.Id==editing.Id);model.Changed();
            TrackEdit();
        }
        LoadZone(null);Reload();
    }

    void PickStations()
    {
        if(editing==null)return;
        firstPick=null;picking=true;plan.SelectPlanPoint=Pick;
        status.Text="Click the first station on the side where parking belongs.";
    }

    bool Pick(V2 point)
    {
        var road=model.Road;
        var world=point+sceneOrigin;
        var hit=JunctionFinder.Project(road,world);
        if(networkModels.Count>0&&NearestRoad(world) is { } other&&other.Road.Id!=road.Id&&
            other.Projection.Distance+1<hit.Distance)
            return SelectRoad(other.Road.Id);
        double station=Math.Clamp(Math.Round(hit.Station,3),0,road.Length);
        if(firstPick==null)
        {
            firstPick=station;
            loading=true;
            double lateral=(world-hit.Point).Dot(road.Alignment.At(hit.Station).Tangent.Left);
            if(Math.Abs(lateral)>.15)side.SelectedIndex=lateral>0?0:1;
            Set("Start station (m)",road.StartingStation+station);
            loading=false;
            if(byCount.IsChecked==true){
                RestorePlanSelection();dirty=true;Render(true);
                return true;
            }
            status.Text="Click the other end of the parking zone.";
            return true;
        }
        RestorePlanSelection();
        loading=true;
        Set("Start station (m)",road.StartingStation+Math.Min(firstPick.Value,station));
        Set("End station (m)",road.StartingStation+Math.Max(firstPick.Value,station));
        loading=false;
        dirty=true;Render(true);
        return true;
    }

    void Changed()
    {
        UpdateAngleFields();
        if(loading||editing==null)return;
        dirty=true;refresh.Stop();refresh.Start();
    }

    bool Render(bool commit)
    {
        refresh.Stop();
        try{
            var road=model.Road;
            var draft=dirty?RoadJson.Clone(road):road;
            ParkingZone? zone=editing;
            if(dirty&&editing!=null){
                zone=ReadZone();
                int index=draft.ParkingZones.FindIndex(z=>z.Id==zone.Id);
                if(index<0)draft.ParkingZones.Add(zone);else draft.ParkingZones[index]=zone;
            }
            if(roadSelected&&plan.Junctions.Any(j=>j.ContainsRoad(draft.Id))){
                var network=JunctionNetwork.Build(plan.Roads.Where(r=>r.Id!=draft.Id).Append(draft),plan.Junctions,[draft.Id]);
                var updated=network.Junctions.Select(p=>(p.Definition.Id,p.Definition.Center,p.Meshes)).ToList();
                var ids=updated.Select(p=>p.Id).ToHashSet();
                plan.Patches=plan.Patches.Where(p=>!ids.Contains(p.Id)).Concat(updated).ToList();
                draft=network.Roads.Single(r=>r.Id==draft.Id);
            }
            var meshes=CorridorBuilder.Build(draft);
            plan.SelectedParking=zone?.Id;plan.SetScene(draft,meshes);sceneOrigin=draft.Origin.XY;
            status.Foreground=Brushes.DarkSlateGray;
            if(!roadSelected)status.Text="Click a road in the plan or choose a working segment.";
            else if(zone==null)status.Text="Add a parking zone or select one from the list.";
            else{
                int count=ParkingGeometry.StallCount(draft,zone);
                status.Text=$"{count} {(count==1?"stall fits":"stalls fit")} between the tapers.";
            }
            if(commit&&dirty){
                model.Checkpoint();road.ParkingZones=draft.ParkingZones;road.JunctionCuts=draft.JunctionCuts;model.Changed();
                editing=zone;dirty=false;BindList(zone?.Id);TrackEdit();
            }
            return true;
        }catch(Exception ex) when(ex is ArgumentException or InvalidOperationException){
            status.Foreground=Brushes.Firebrick;
            status.Text=dirty?$"{ex.Message} The plan shows the last valid layout. You can switch segments and return to this draft.":ex.Message;
            return false;
        }
    }

    ParkingZone ReadZone()
    {
        var zone=RoadJson.Clone(editing!);
        zone.Left=side.SelectedIndex==0;zone.Layout=(ParkingLayout)layout.SelectedItem;
        zone.Start=Get("Start station (m)")-model.Road.StartingStation;
        zone.End=Get("End station (m)")-model.Road.StartingStation;
        zone.StallLength=Get("Stall length (m)");zone.StallWidth=Get("Stall width (m)");
        if(zone.Layout==ParkingLayout.Angled)zone.Angle=Get("Angle from road (°)");
        zone.Transition=Get("Taper at each end (m)");zone.ManeuverWidth=Get("Maneuver strip (m)");
        zone.SlopePercent=Get("Cross slope (%)");zone.ReverseAngle=reverse.IsChecked==true;zone.MarkStalls=markings.IsChecked==true;
        zone.RequestedStalls=null;
        if(byCount.IsChecked==true){
            double count=Get("Stall count");
            if(count<1||count>5000||count!=Math.Truncate(count))throw new ArgumentException("Enter a whole stall count from 1 to 5000.");
            zone.RequestedStalls=(int)count;
            zone.End=ParkingGeometry.EndForStalls(model.Road,zone,(int)count);
            loading=true;Set("End station (m)",model.Road.StartingStation+zone.End);loading=false;
        }
        return zone;
    }

    void LoadZone(ParkingZone? zone)
    {
        loading=true;editing=zone;dirty=false;RestorePlanSelection();
        fields.IsEnabled=zone!=null;
        if(zone!=null){
            side.SelectedIndex=zone.Left?0:1;layout.SelectedItem=zone.Layout;
            Set("Start station (m)",model.Road.StartingStation+zone.Start);
            Set("End station (m)",model.Road.StartingStation+zone.End);
            Set("Stall length (m)",zone.StallLength);Set("Stall width (m)",zone.StallWidth);
            Set("Angle from road (°)",zone.Angle);Set("Taper at each end (m)",zone.Transition);
            Set("Maneuver strip (m)",zone.ManeuverWidth);Set("Cross slope (%)",zone.SlopePercent);
            reverse.IsChecked=zone.ReverseAngle;markings.IsChecked=zone.MarkStalls;
            byCount.IsChecked=zone.RequestedStalls.HasValue;Set("Stall count",zone.RequestedStalls??3);
        }
        UpdateAngleFields();loading=false;
    }

    void BindList(Guid? selected)
    {
        loading=true;
        var rows=model.Road.ParkingZones.OrderBy(z=>z.Start).Select(z=>new ZoneRow(z.Id,
            $"{(z.Left?"Left":"Right")} {z.Layout}  {Metric.Station(z.Start+model.Road.StartingStation)} – {Metric.Station(z.End+model.Road.StartingStation)}")).ToList();
        zones.ItemsSource=rows;zones.SelectedItem=rows.FirstOrDefault(z=>z.Id==selected);
        loading=false;
    }

    void UpdateAngleFields()
    {
        bool angled=layout.SelectedItem is ParkingLayout.Angled;
        if(numbers.TryGetValue("Angle from road (°)",out var angle))angle.IsEnabled=angled;
        reverse.IsEnabled=angled;
        if(numbers.TryGetValue("Stall count",out var count))count.IsEnabled=byCount.IsChecked==true;
        if(numbers.TryGetValue("End station (m)",out var end))end.IsReadOnly=byCount.IsChecked==true;
    }

    void TrackEdit()
    {
        editedRoads.Add(model.Road.Id);
        plan.InvalidateRoad(model.Road.Id);
    }

    void RestorePlanSelection()
    {
        picking=false;
        plan.SelectPlanPoint=networkModels.Count>0?ChooseRoad:null;
    }

    (RoadDefinition Road,(V2 Point,double Station,double Distance) Projection)? NearestRoad(V2 world)
    {
        var hit=networkModels.Values.Select(m=>(m.Road,Projection:JunctionFinder.Project(m.Road,world)))
            .OrderBy(hit=>hit.Projection.Distance).FirstOrDefault();
        if(hit.Road==null||hit.Projection.Distance>Math.Max(hit.Road.Section.Left.Sum(c=>c.Width),
            hit.Road.Section.Right.Sum(c=>c.Width))+2)return null;
        return hit;
    }

    bool ChooseRoad(V2 point)=>NearestRoad(point+sceneOrigin) is { } hit&&
        (!roadSelected||model.Road.Id!=hit.Road.Id)&&SelectRoad(hit.Road.Id);

    bool SelectRoad(Guid id)
    {
        if(roadSelected&&model.Road.Id==id)return true;
        if(roadSelected&&editing!=null&&(picking||!CommitPending())){
            drafts[model.Road.Id]=new(editing,side.SelectedIndex,(ParkingLayout)layout.SelectedItem,
                byCount.IsChecked==true,reverse.IsChecked==true,markings.IsChecked==true,
                numbers.ToDictionary(x=>x.Key,x=>x.Value.Text));
        }
        model=networkModels[id];roadSelected=true;
        if(addButton!=null)addButton.IsEnabled=true;
        loading=true;roadPicker.SelectedItem=model.Road;loading=false;
        LoadZone(null);Reload();
        if(drafts.Remove(id,out var draft)){
            LoadZone(draft.Zone);BindList(draft.Zone.Id);
            loading=true;
            side.SelectedIndex=draft.Side;layout.SelectedItem=draft.Layout;byCount.IsChecked=draft.ByCount;
            reverse.IsChecked=draft.Reverse;markings.IsChecked=draft.Markings;
            foreach(var (key,text) in draft.Values)numbers[key].Text=text;
            loading=false;dirty=true;Render(false);
        }
        return true;
    }

    void Field(string label,Control input)
    {
        var row=new DockPanel{Margin=new(4,2,4,2)};
        row.Children.Add(new Label{Content=label,Target=input,Width=145,Padding=new(0),VerticalAlignment=VerticalAlignment.Center});
        input.MinHeight=24;row.Children.Add(input);fields.Children.Add(row);
    }

    double Get(string label)=>double.TryParse(numbers[label].Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double value)&&double.IsFinite(value)
        ?value:throw new ArgumentException($"Enter a number for {label.ToLower(CultureInfo.CurrentCulture)}.");
    void Set(string label,double value)=>numbers[label].Text=value.ToString(
        label.EndsWith("station (m)",StringComparison.Ordinal)?"0.###":"G",CultureInfo.CurrentCulture);
}
