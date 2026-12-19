using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.VerticalProfile;
using RoadDesigner.UI.ViewModels;
namespace RoadDesigner.UI.ProfileEditor;
public sealed class ProfilePlot(RoadEditorViewModel vm) : FrameworkElement
{
    public event Action? Edited;
    public event Action<string>? Error;
    double zoom=1; Vector pan; Point previous; ProfilePoint? selected;
    public List<GroundPoint>? Ground {get;set;}
    public IReadOnlyList<RoadDefinition> Roads { get; set; } = [];
    double minStation, maxStation, minZ,maxZ;
    public ProfilePoint? SelectedPoint=>selected??lastSelected;
    ProfilePoint? lastSelected;
    Point Screen(double s,double z)=>new(55+(s-minStation)/Math.Max(maxStation-minStation,.001)*(ActualWidth-80)*zoom+pan.X,ActualHeight-35-(z-minZ)/Math.Max(maxZ-minZ,1)*(ActualHeight-65)*zoom+pan.Y);
    (double S,double Z) World(Point p)=>( (p.X-55-pan.X)/(ActualWidth-80)/zoom*(maxStation-minStation)+minStation,minZ+(ActualHeight-35+pan.Y-p.Y)/(ActualHeight-65)/zoom*Math.Max(maxZ-minZ,1));
    public void Fit(){zoom=1;pan=new();InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        try{RenderProfile(dc);}catch(Exception ex){Error?.Invoke(ex.Message);}
    }
    void RenderProfile(DrawingContext dc)
    {
        base.OnRender(dc);dc.DrawRectangle(Brushes.White,new Pen(Brushes.LightGray,1),new Rect(RenderSize));
        var r=vm.Road;if(r.Profile.Points.Count<2)return;
        try{r.Profile.Validate(r.Length);}catch(ArgumentException ex){Text(dc,ex.Message,new(15,20),Brushes.Firebrick);return;}
        var references=RoadReferences.Crossings(r,Roads).ToList();
        var ground=Ground??r.Ground;
        var samples=references.SelectMany(trace => trace.Points).ToList();
        minStation=samples.Select(p=>p.X).Append(0).Min(); maxStation=samples.Select(p=>p.X).Append(r.Length).Max();
        var zs=r.Profile.Points.Select(p=>p.Elevation).Concat(ground.Where(p=>p.IsAvailable).Select(p=>p.Elevation)).Concat(samples.Select(p=>p.Y)).ToArray();if(selected==null){minZ=zs.Min()-1;maxZ=zs.Max()+1;}
        void Line(double a,double b,double c,double d,Brush brush,double thickness=1)=>dc.DrawLine(new Pen(brush,thickness),Screen(a,b),Screen(c,d));
        for(int i=0;i<=8;i++){double s=r.Length*i/8;Line(s,minZ,s,maxZ,Brushes.WhiteSmoke);Text(dc,Metric.Station(r.StartingStation+s),new(Screen(s,minZ).X,ActualHeight-22),Brushes.Gray);double z=minZ+(maxZ-minZ)*i/8;Text(dc,$"{z:F1}",new(2,Screen(0,z).Y),Brushes.Gray);}
        if(ground.Count>0)for(int i=1;i<=300;i++)
        {
            double a=r.Length*(i-1)/300,b=r.Length*i/300,da=r.Profile.ElevationAt(a),db=r.Profile.ElevationAt(b);
            if(ProfileRow.GroundAt(ground,a) is not double ga||ProfileRow.GroundAt(ground,b) is not double gb)continue;
            var path=new StreamGeometry();using(var context=path.Open()){context.BeginFigure(Screen(a,ga),true,true);context.LineTo(Screen(b,gb),true,false);context.LineTo(Screen(b,db),true,false);context.LineTo(Screen(a,da),true,false);}dc.DrawGeometry(new SolidColorBrush(da>ga?Color.FromArgb(45,205,155,60):Color.FromArgb(45,70,135,185)),null,path);
        }
        for(int i=1;i<ground.Count;i++)if(ground[i-1].IsAvailable&&ground[i].IsAvailable)Line(ground[i-1].Station,ground[i-1].Elevation,ground[i].Station,ground[i].Elevation,Brushes.ForestGreen,2);
        try{for(int i=1;i<=300;i++){double a=r.Length*(i-1)/300,b=r.Length*i/300;Line(a,r.Profile.ElevationAt(a),b,r.Profile.ElevationAt(b),Brushes.Firebrick,2);}}catch(ArithmeticException){}
        ToolTip=references.Count==0?null:string.Join("\n",references.Select(t=>$"{t.Name}  {Metric.Station(t.Station)}   CL {t.AxisElevation:F3} m   ·   edges {t.Points[0].Y:F3} / {t.Points[^1].Y:F3} m"));
        foreach(var trace in references)
        {
            for(int i=1;i<trace.Points.Count;i++){
                var a=trace.Points[i-1]; var b=trace.Points[i];
                Line(a.X,a.Y,b.X,b.Y,Brushes.Teal,2.5);
            }
            var high=trace.Points.MaxBy(p=>p.Y);
            var label=Screen(high.X,high.Y);
            Text(dc,$"{trace.Name}  {Metric.Station(trace.Station)}  CL {trace.AxisElevation:F3} m",new(Math.Clamp(label.X,4,Math.Max(4,ActualWidth-205)),label.Y-19),Brushes.Teal);
        }
        foreach(var p in r.Profile.Points)dc.DrawEllipse(Brushes.Firebrick,null,Screen(p.Station,p.Elevation),5,5);
        for(int i=0;i<r.Profile.Points.Count-1;i++){var a=r.Profile.Points[i];var b=r.Profile.Points[i+1];Text(dc,$"{r.Profile.Grade(i)*100:F2}%",Screen((a.Station+b.Station)/2,(a.Elevation+b.Elevation)/2),Brushes.Firebrick);}
        Text(dc,"Elevation m · Station m · Design (red) · Existing terrain (green)",new(55,5),Brushes.DimGray);
        int missing=ground.Count(p=>!p.IsAvailable);if(missing>0)Text(dc,$"Existing ground unavailable at {missing} samples; gaps are not interpolated.",new(55,21),Brushes.DarkOrange);
    }
    internal static void Text(DrawingContext dc,string text,Point p,Brush brush)=>dc.DrawText(new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),11,brush,1),p);
    protected override void OnMouseWheel(MouseWheelEventArgs e){zoom=Math.Clamp(zoom*(e.Delta>0?1.15:1/1.15),0.5,12);InvalidateVisual();}
    protected override void OnMouseDown(MouseButtonEventArgs e){base.OnMouseDown(e);try{vm.Road.Profile.Validate(vm.Road.Length);previous=e.GetPosition(this);if(e.ChangedButton==MouseButton.Left){selected=vm.Road.Profile.Points.FirstOrDefault(p=>(Screen(p.Station,p.Elevation)-previous).Length<10);if(selected!=null)vm.Checkpoint();else if(e.ClickCount==2){var w=World(previous);if(w.S>0&&w.S<vm.Road.Length&&vm.Road.Profile.Points.All(p=>Math.Abs(p.Station-w.S)>0.02)){vm.Checkpoint();vm.Road.Profile.Points.Add(new(){Station=w.S,Elevation=w.Z});vm.Road.Profile.Points.Sort((a,b)=>a.Station.CompareTo(b.Station));Edited?.Invoke();}}}CaptureMouse();}catch(Exception ex){selected=null;Error?.Invoke(ex.Message);}}
    protected override void OnMouseMove(MouseEventArgs e){try{var p=e.GetPosition(this);if(e.MiddleButton==MouseButtonState.Pressed){pan+=p-previous;InvalidateVisual();}if(selected!=null&&e.LeftButton==MouseButtonState.Pressed){var w=World(p);int i=vm.Road.Profile.Points.IndexOf(selected);if(i<0){selected=null;return;}if(i>0&&i<vm.Road.Profile.Points.Count-1)selected.Station=Math.Clamp(w.S,vm.Road.Profile.Points[i-1].Station+0.01,vm.Road.Profile.Points[i+1].Station-0.01);if(double.IsFinite(w.Z))selected.Elevation=w.Z;Edited?.Invoke();}previous=p;}catch(Exception ex){selected=null;ReleaseMouseCapture();Error?.Invoke(ex.Message);}}
    protected override void OnMouseUp(MouseButtonEventArgs e){if(selected!=null)lastSelected=selected;selected=null;ReleaseMouseCapture();}
}
public sealed class SectionPlot(RoadEditorViewModel vm):FrameworkElement
{
    public TerrainSurface? Surface {get;set;}
    protected override void OnRender(DrawingContext dc)
    {
        try{RenderSection(dc);}catch(Exception ex){ProfilePlot.Text(dc,ex.Message,new(15,20),Brushes.Firebrick);}
    }
    void RenderSection(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.White,null,new Rect(RenderSize));var s=vm.Road.Section;
        try{s.Validate();}catch(ArgumentException ex){ProfilePlot.Text(dc,ex.Message,new(15,20),Brushes.Firebrick);return;}
        double width=Math.Max(1,s.Left.Sum(c=>c.Width)+s.Right.Sum(c=>c.Width));double scale=(ActualWidth-80)/width;double center=40+s.Left.Sum(c=>c.Width)*scale;
        var ground=Surface==null?[]:ProfileGround.Across(Surface,vm.Road,0);
        double datum=vm.Road.Profile.ElevationAt(0);
        var allZ=ground.Where(p=>p.IsAvailable).Select(p=>p.Elevation-datum).Append(0).ToList();
        foreach(var side in new[]{s.Left,s.Right}){
            double z=0;foreach(var c in side){z+=c.ElevationOffset;allZ.Add(z);z+=c.Width*c.SlopePercent/100;allZ.Add(z-c.Thickness);allZ.Add(z);}
        }
        double sy=Math.Min(scale,85/Math.Max(.01,allZ.Max()-allZ.Min()));
        double zero=65+(allZ.Max()+allZ.Min())*sy/2;
        dc.DrawLine(new Pen(Brushes.LightGray,1),new(center,10),new(center,ActualHeight));
        foreach(var (list,sign) in new[]{(s.Left,-1),(s.Right,1)})
        {
            double x=0,z=0;int index=0;
            foreach(var c in list)
            {
                z+=c.ElevationOffset;double end=z+c.Width*c.SlopePercent/100;Point a=new(center+sign*x*scale,zero-z*sy),b=new(center+sign*(x+c.Width)*scale,zero-end*sy);
                var path=new StreamGeometry();using(var context=path.Open()){context.BeginFigure(a,true,true);context.LineTo(b,true,false);context.LineTo(new(b.X,b.Y+c.Thickness*sy),true,false);context.LineTo(new(a.X,a.Y+c.Thickness*sy),true,false);}
                var brush=c.Type==Core.CrossSection.ComponentType.TrafficLane?Brushes.DimGray:Brushes.LightSlateGray;dc.DrawGeometry(brush,new Pen(Brushes.White,1),path);
                string label=$"{c.Width:F2} m / {c.SlopePercent:F1}%";double labelY=130+index%3*20,labelX=(a.X+b.X)/2;
                var text=new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),11,Brushes.Black,1);
                dc.DrawLine(new Pen(Brushes.LightGray,1),new(labelX,Math.Max(a.Y,b.Y)+5),new(labelX,labelY-2));dc.DrawText(text,new(labelX-text.Width/2,labelY));x+=c.Width;z=end;index++;
            }
        }
        for(int i=1;i<ground.Count;i++){
            var a=ground[i-1];var b=ground[i];if(a.IsAvailable&&b.IsAvailable)
                dc.DrawLine(new Pen(Brushes.ForestGreen,2),new(center+a.Station*scale,zero-(a.Elevation-datum)*sy),new(center+b.Station*scale,zero-(b.Elevation-datum)*sy));
        }
        ProfilePlot.Text(dc,Surface==null?"Typical section":$"Typical section at {Metric.Station(vm.Road.StartingStation)} · Terrain (green)",new(20,10),Brushes.DimGray);
    }
}
