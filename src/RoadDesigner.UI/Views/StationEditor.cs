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
    readonly Canvas drawing=new(){Height=245,Background=Brushes.White};
    readonly TextBlock notice=new(){Margin=new(12),Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap};
    readonly Button save=new(){Content="Save section",Padding=new(20,7,20,7),Margin=new(6),IsDefault=true};
    readonly List<Action> readers=[];
    public bool ApplyRequested {get;private set;}
    public List<LocalSection> Result=>draft.Controls;
    public StationEditor(RoadDefinition road,double d)
    {
        draft=RoadJson.Clone(road);station=d;
        Title=$"Cross section   {Metric.Station(road.StartingStation+d)}    |    Axis {road.Profile.ElevationAt(d):F3} m";
        Width=930;MinWidth=790;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new StackPanel{Margin=new(14)};Content=root;
        root.Children.Add(new TextBlock{Text=Title,FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new(6)});
        root.Children.Add(drawing);
        root.Children.Add(new TextBlock{Text="Looking along the road   ·   Positive slope rises outward   ·   Vertical scale exaggerated",Margin=new(6)});
        foreach(bool left in new[]{true,false})AddSide(root,left);
        root.Children.Add(notice);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        root.Children.Add(footer);
        footer.Children.Add(new Button{Content="Cancel",IsCancel=true,Padding=new(18,7,18,7),Margin=new(6)});
        footer.Children.Add(save);
        var apply=new Button{Content="Apply road to Revit",Padding=new(20,7,20,7),Margin=new(6)};
        apply.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=save});
        apply.Click+=(_,_)=>{Refresh();if(save.IsEnabled){ApplyRequested=true;DialogResult=true;}};
        footer.Children.Add(apply);
        save.Click+=(_,_)=>{Refresh();if(save.IsEnabled)DialogResult=true;};
        drawing.SizeChanged+=(_,_)=>Refresh();Refresh();
    }
    void AddSide(Panel root,bool left)
    {
        string name=left?"Left":"Right";
        var side=left?draft.Section.Left:draft.Section.Right;
        var lane=side.FirstOrDefault(c=>c.Type==ComponentType.TrafficLane);
        if(lane==null)return;
        var existing=draft.Controls.FirstOrDefault(p=>!p.Driveway&&p.Left==left&&Math.Abs(p.Station-station)<1e-6);
        var (a,b)=Site.Heights(draft,left,lane,station);
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(5)};
        root.Children.Add(row);
        var enabled=new CheckBox{Content=name+" override",IsChecked=existing!=null,Width=118,VerticalAlignment=VerticalAlignment.Center};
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
            notice.Text="Clear an override to restore the underlying slope. Save section edits the draft. Apply road to Revit generates the entire road or network.";
        }
        catch(Exception e){notice.Foreground=Brushes.Firebrick;notice.Text=e.Message;save.IsEnabled=false;}
    }
    void Draw()
    {
        drawing.Children.Clear();
        double w=drawing.ActualWidth;
        if(w<100)return;
        double left=draft.Section.Left.Sum(c=>c.Width),right=draft.Section.Right.Sum(c=>c.Width);
        double sx=(w-110)/(left+right),origin=55+left*sx,z=draft.Profile.ElevationAt(station);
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
        double sy=122/(hi-lo);
        void Label(string s,double x,double y)
        {
            var t=new TextBlock{Text=s,Foreground=Brushes.DarkSlateGray,FontSize=12,FontWeight=FontWeights.SemiBold};
            t.Measure(new Size(double.PositiveInfinity,100));Canvas.SetLeft(t,Math.Clamp(x-t.DesiredSize.Width/2,0,w-t.DesiredSize.Width));
            Canvas.SetTop(t,y);drawing.Children.Add(t);
        }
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
                Label($"{c.Width:F2} m",(x+y)/2,201);
                Label($"{z+b:F3}",y,36);
            }
        }
        Label($"CL  {z:F3} m",origin,8);
        Label($"LEFT   {left:F2} m",90,222);Label($"RIGHT   {right:F2} m",w-90,222);
    }
}
