using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Geometry;

namespace RoadDesigner.UI.Views;

public sealed class StationEditor:Window
{
    readonly RoadDefinition draft;
    readonly double station;
    readonly List<Core.VerticalProfile.GroundPoint> ground;
    readonly List<ReferenceTrace> references;
    readonly Canvas drawing=new(){Height=245,Background=Brushes.White};
    readonly TextBlock notice=new(){Margin=new(12),Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap};
    readonly Button save=new(){Content="Save section",Padding=new(20,7,20,7),Margin=new(6),IsDefault=true};
    readonly List<Action> readers=[];
    public bool ApplyRequested {get;private set;}
    public List<LocalSection> Result=>draft.Controls;
    public StationEditor(RoadDefinition road,double d,IEnumerable<RoadDefinition>? roads=null,TerrainSurface? surface=null)
    {
        ground=surface==null?[]:ProfileGround.Across(surface,road,d);
        references=RoadReferences.Longitudinals(road,d,roads??[]).ToList();
        draft=RoadJson.Clone(road);station=d;
        Title=$"{road.Name}    /    Cross section   {Metric.Station(road.StartingStation+d)}    |    Axis {road.Profile.ElevationAt(d):F3} m";
        Width=930;MinWidth=790;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brushes.WhiteSmoke; FontFamily=new FontFamily("Segoe UI");
        var layout=new DockPanel{Margin=new(12)};Content=layout;MaxHeight=SystemParameters.WorkArea.Height;
        var editPanel=new StackPanel();DockPanel.SetDock(editPanel,Dock.Bottom);layout.Children.Add(editPanel);
        var root=new StackPanel();layout.Children.Add(new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var header=new DockPanel{Background=new SolidColorBrush(Color.FromRgb(32,57,73)),LastChildFill=true};
        header.Children.Add(new TextBlock{Text=draft.Name+"   /   CROSS SECTION",FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,Margin=new(14,12,20,12)});
        header.Children.Add(new TextBlock{Text=$"STA  {Metric.Station(road.StartingStation+d)}      CL  {road.Profile.ElevationAt(d):F3} m",HorizontalAlignment=HorizontalAlignment.Right,FontFamily=new FontFamily("Consolas"),Foreground=Brushes.White,FontSize=15,Margin=new(12)});
        root.Children.Add(header);
        root.Children.Add(new Border{Child=drawing,BorderBrush=Brushes.LightSlateGray,BorderThickness=new(1),Margin=new(4,8,4,2)});
        foreach(var contact in RoadReferences.Contacts(road,d,roads??[]))root.Children.Add(LongitudinalPlot(contact,surface));
        foreach(var trace in references) root.Children.Add(new TextBlock{Text=$"━━  {trace.Name}   ·   longitudinal profile   ·   {Metric.Station(trace.Station)}   ·   CL {trace.AxisElevation:F3} m",Foreground=Brushes.Teal,Margin=new(8,2,8,2)});
        root.Children.Add(new TextBlock{Text="Offsets and elevations in metres   ·   Looking in the direction of increasing station   ·   Vertical scale exaggerated",Margin=new(6)});
        foreach(bool left in new[]{true,false})AddSide(editPanel,left);
        editPanel.Children.Add(notice);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        editPanel.Children.Add(footer);
        footer.Children.Add(new Button{Content="Cancel",IsCancel=true,Padding=new(18,7,18,7),Margin=new(6)});
        footer.Children.Add(save);
        var apply=new Button{Content="Apply road to Revit",Padding=new(20,7,20,7),Margin=new(6)};
        apply.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=save});
        apply.Click+=(_,_)=>{Refresh();if(save.IsEnabled){ApplyRequested=true;DialogResult=true;}};
        footer.Children.Add(apply);
        save.Click+=(_,_)=>{Refresh();if(save.IsEnabled)DialogResult=true;};
        drawing.SizeChanged+=(_,_)=>Refresh();Refresh();
    }
    static FrameworkElement LongitudinalPlot(RoadContact contact,TerrainSurface? surface)
    {
        var road=contact.Road;
        var terrain=surface==null?road.Ground:ProfileGround.Along(surface,road);
        var chart=new Canvas{Height=95,Background=Brushes.White,ClipToBounds=true};
        chart.SizeChanged+=(_,_)=>{
            chart.Children.Clear();
            if(chart.ActualWidth<120)return;
            var stations=Core.Corridor.CorridorBuilder.Stations(road).Append(contact.Station).Distinct().Order().ToList();
            var levels=stations.Select(road.Profile.ElevationAt).ToList();
            var elevations=levels.Concat(terrain.Where(p=>p.IsAvailable).Select(p=>p.Elevation)).ToList();
            double low=elevations.Min(),high=elevations.Max();
            double X(double d)=>62+(chart.ActualWidth-145)*d/road.Length;
            double Y(double z)=>66-(z-low)*34/Math.Max(.01,high-low);
            void Text(string text,double x,double y){
                var label=new TextBlock{Text=text,Foreground=Brushes.DarkSlateGray,FontSize=11};
                Canvas.SetLeft(label,x);Canvas.SetTop(label,y);chart.Children.Add(label);
            }
            Text($"{road.Name}   /   LONGITUDINAL PROFILE     ·     STA {Metric.Station(road.StartingStation+contact.Station)}     ·     CL {road.Profile.ElevationAt(contact.Station):F3} m",8,2);
            Text($"{high:F3}",8,25);Text($"{low:F3}",8,60);
            Text(Metric.Station(road.StartingStation),X(0),72);Text(Metric.Station(road.StartingStation+road.Length),X(road.Length)-10,72);
            var line=new System.Windows.Shapes.Polyline{Stroke=Brushes.Teal,StrokeThickness=2};
            for(int i=0;i<stations.Count;i++)line.Points.Add(new(X(stations[i]),Y(levels[i])));
            for(int i=1;i<terrain.Count;i++){
                var a=terrain[i-1];var b=terrain[i];if(a.IsAvailable&&b.IsAvailable)
                    chart.Children.Add(new System.Windows.Shapes.Line{X1=X(a.Station),X2=X(b.Station),Y1=Y(a.Elevation),Y2=Y(b.Elevation),Stroke=Brushes.ForestGreen,StrokeThickness=1.5});
            }
            chart.Children.Add(line);double marker=X(contact.Station);
            chart.Children.Add(new System.Windows.Shapes.Line{X1=marker,X2=marker,Y1=23,Y2=69,Stroke=Brushes.DarkOrange,StrokeThickness=1.5});
        };
        return new Border{Child=chart,BorderBrush=Brushes.LightSlateGray,BorderThickness=new(1),Margin=new(4,3,4,2)};
    }
    void AddSide(Panel root,bool left)
    {
        string name=left?"Left":"Right";
        var side=left?draft.Section.Left:draft.Section.Right;
        var lane=side.FirstOrDefault(c=>c.Type==Site.SlopeSurface(side));
        if(lane==null)return;
        var existing=draft.Controls.FirstOrDefault(p=>!p.Driveway&&p.Left==left&&Math.Abs(p.Station-station)<1e-6);
        var (a,b)=Site.Heights(draft,left,lane,station);
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(5)};
        root.Children.Add(row);
        var enabled=new CheckBox{Content=name+" "+lane.Type,IsChecked=existing!=null,Width=118,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(enabled);
        TextBox Field(string title,double value)
        {
            row.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center});
            var box=new TextBox{Text=value.ToString(),Margin=new(6),Width=76,Padding=new(5)};
            row.Children.Add(box);return box;
        }
        var slope=Field("Slope %",existing?.Slope??Math.Round((b-a)*100/lane.Width,4));
        var before=Field("Before m",existing?.Before??20);
        var after=Field("After m",existing?.After??20);
        var smooth=new CheckBox{Content="Smooth",IsChecked=existing?.Smooth??true,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(smooth);
        readers.Add(()=>{
            if(enabled.IsChecked!=true)return;
            draft.Controls.Add(new LocalSection{Station=station,Left=left,Slope=double.Parse(slope.Text),
                Before=double.Parse(before.Text),After=double.Parse(after.Text),Smooth=smooth.IsChecked==true});
        });
        foreach(var field in new[]{slope,before,after})field.TextChanged+=(_,_)=>{enabled.IsChecked=true;Refresh();};
        enabled.Click+=(_,_)=>Refresh();smooth.Click+=(_,_)=>{enabled.IsChecked=true;Refresh();};
    }
    void Refresh()
    {
        try
        {
            draft.Controls.RemoveAll(p=>!p.Driveway&&Math.Abs(p.Station-station)<1e-6);
            foreach(var read in readers)read();
            draft.Validate();Draw();save.IsEnabled=true;
            notice.Foreground=Brushes.DarkSlateGray;
            notice.Text=references.Count==0?"Save section updates the road draft.":string.Join("    ·    ",references.Select(r=>$"{r.Name}    Δ CL  {draft.Profile.ElevationAt(station)-r.AxisElevation:+0.000;-0.000;0.000} m"));
        }
        catch(Exception e){notice.Foreground=Brushes.Firebrick;notice.Text=e.Message;save.IsEnabled=false;}
    }
    void Draw()
    {
        drawing.Children.Clear();
        double w=drawing.ActualWidth;
        if(w<100)return;
        double left=draft.Section.Left.Sum(c=>c.Width),right=draft.Section.Right.Sum(c=>c.Width);
        var offsets=references.SelectMany(r=>r.Points).Select(p=>p.X).Concat(ground.Select(p=>p.Station)).ToList();
        double minOffset=offsets.Append(-left).Min(),maxOffset=offsets.Append(right).Max();
        double sx=(w-140)/(maxOffset-minOffset),origin=74-minOffset*sx,z=draft.Profile.ElevationAt(station);
        var pieces=new List<(SectionComponent C,double X,double Y,double A,double B)>();
        foreach(bool isLeft in new[]{true,false})
        {
            double x=origin;
            foreach(var c in isLeft?draft.Section.Left:draft.Section.Right)
            {
                var (a,b)=Site.Heights(draft,isLeft,c,station);
                double next=x+(isLeft?-1:1)*c.Width*sx;
                pieces.Add((c,x,next,a,b));x=next;
            }
        }
        double hi=pieces.Max(p=>Math.Max(p.A,p.B)),lo=pieces.Min(p=>Math.Min(p.A,p.B)-p.C.Thickness);
        var levels=references.SelectMany(r=>r.Points).Select(p=>p.Y-z).Concat(ground.Where(p=>p.IsAvailable).Select(p=>p.Elevation-z)).ToList();
        hi=levels.Append(hi).Max(); lo=levels.Append(lo).Min();
        double sy=122/Math.Max(.01,hi-lo);
        void Line(double x1,double y1,double x2,double y2,Brush color,double weight) =>
            drawing.Children.Add(new System.Windows.Shapes.Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=color,StrokeThickness=weight});
        for(int i=0;i<=4;i++)Line(38,70+i*30.5,w-30,70+i*30.5,Brushes.Gainsboro,1);
        Line(origin,30,origin,198,Brushes.LightSlateGray,1);
        void Label(string s,double x,double y)
        {
            var t=new TextBlock{Text=s,Foreground=Brushes.DarkSlateGray,FontSize=12,FontWeight=FontWeights.SemiBold};
            t.Measure(new Size(double.PositiveInfinity,100));Canvas.SetLeft(t,Math.Clamp(x-t.DesiredSize.Width/2,0,w-t.DesiredSize.Width));
            Canvas.SetTop(t,y);drawing.Children.Add(t);
        }
        for(int i=0;i<=4;i++)Label($"{z+hi-(hi-lo)*i/4:F3}",32,62+i*30.5);
        foreach(var (c,x,y,a,b) in pieces)
        {
            double u=70+(hi-a)*sy,v=70+(hi-b)*sy,h=c.Thickness*sy;
            drawing.Children.Add(new System.Windows.Shapes.Polygon{Stroke=Brushes.DarkSlateGray,StrokeThickness=1,
                Fill=c.Type switch{ComponentType.TrafficLane=>Brushes.SlateGray,ComponentType.GreenStrip=>Brushes.DarkSeaGreen,
                ComponentType.Gutter=>Brushes.LightSteelBlue,_=>Brushes.LightGray},
                Points=new(){new(x,u),new(y,v),new(y,v+h),new(x,u+h)},
                ToolTip=$"{c.Type}   {c.Width:F2} m   {(b-a)*100/c.Width:F2}%   {z+a:F3} → {z+b:F3} m"});
            if(Math.Abs(x-y)>61){
                Label($"{(b-a)*100/c.Width:F2}%",(x+y)/2,(u+v)/2-23);
                Line(x,198,y,198,Brushes.SlateGray,.8);Line(x,194,x,202,Brushes.SlateGray,1);Line(y,194,y,202,Brushes.SlateGray,1);
                Label($"{c.Width:F2} m",(x+y)/2,200);
                Label($"{z+b:F3}",y,36);
            }
        }
        foreach(var trace in references)
            for(int i=1;i<trace.Points.Count;i++){
                var a=trace.Points[i-1]; var b=trace.Points[i];
                Line(origin+a.X*sx,70+(hi+z-a.Y)*sy,origin+b.X*sx,70+(hi+z-b.Y)*sy,Brushes.Teal,2.5);
            }
        for(int i=1;i<ground.Count;i++){
            var a=ground[i-1];var b=ground[i];if(a.IsAvailable&&b.IsAvailable)
                Line(origin+a.Station*sx,70+(hi+z-a.Elevation)*sy,origin+b.Station*sx,70+(hi+z-b.Elevation)*sy,Brushes.ForestGreen,2);
        }
        if(ground.Count>0)Label(ground.Any(p=>p.IsAvailable)?"Terrain (green)":"No terrain at section",100,8);
        Label($"CL  {z:F3} m",origin,8);
        Label($"LEFT   {left:F2} m",90,222);Label($"RIGHT   {right:F2} m",w-90,222);
    }
}
