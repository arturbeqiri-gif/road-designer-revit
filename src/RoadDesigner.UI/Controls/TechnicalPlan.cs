using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;

namespace RoadDesigner.UI.Controls;

public sealed class TechnicalPlan:FrameworkElement
{
    public event Action<double>? Picked;
    readonly List<(Point A,Point B,Rect Label,double Station)> hits=[];
    readonly List<(StreamGeometry Shape,Brush Fill)> shapes=[];
    readonly List<Point> axisPoints=[];
    readonly List<(Point A,Point B,double Station,string Label,bool Edited)> sections=[];
    Rect bounds;
    double zoom=1;
    Vector pan;
    Point last;
    double? selected;
    static readonly Brush ink=Brushes.DarkSlateGray;
    public TechnicalPlan()
    {
        ClipToBounds=true;
        MouseWheel+=(_,e)=>{
            double next=Math.Clamp(zoom*(e.Delta>0?1.25:.8),.1,1000);
            var delta=e.GetPosition(this)-new Point(ActualWidth/2,ActualHeight/2);
            pan=delta-(delta-pan)*(next/zoom);zoom=next;InvalidateVisual();e.Handled=true;
        };
        MouseDown+=(_,e)=>{
            last=e.GetPosition(this);
            if(e.ChangedButton==MouseButton.Left&&OpenAt(last))
            {
                e.Handled=true;return;
            }
            CaptureMouse();
        };
        MouseMove+=(_,e)=>{
            var p=e.GetPosition(this);
            if(IsMouseCaptured){pan+=p-last;last=p;InvalidateVisual();}
            Cursor=IsMouseCaptured?Cursors.SizeAll:Pick(p)!=null?Cursors.Hand:Cursors.Arrow;
        };
        MouseUp+=(_,_)=>ReleaseMouseCapture();
    }
    public bool OpenAt(Point p)
    {
        if(Pick(p) is not double d)return false;
        selected=d;InvalidateVisual();Picked?.Invoke(d);return true;
    }
    public double? Pick(Point p)
    {
        double nearest=7;
        double? result=null;
        foreach(var h in hits)
        {
            if(h.Label.Contains(p))return h.Station;
            var v=h.B-h.A;
            double t=Math.Clamp(Vector.Multiply(p-h.A,v)/Math.Max(1e-12,v.LengthSquared),0,1);
            double distance=(p-(h.A+v*t)).Length;
            if(distance<nearest){nearest=distance;result=h.Station;}
        }
        return result;
    }
    public void Fit(){pan=default;zoom=1;InvalidateVisual();}
    public void SetScene(RoadDefinition? definition,IEnumerable<ComponentMesh> meshes)
    {
        bounds=Rect.Empty;shapes.Clear();hits.Clear();axisPoints.Clear();sections.Clear();
        if(definition is {} r)
        {
            foreach(double s in CorridorBuilder.Stations(r)){
                var p=r.Alignment.At(s).Point;axisPoints.Add(new Point(p.X,-p.Y));
            }
            double left=r.Section.Left.Sum(c=>c.Width),right=r.Section.Right.Sum(c=>c.Width);
            var edits=r.Controls.Select(c=>c.Station).ToHashSet();
            var cuts=Enumerable.Range(0,(int)Math.Ceiling(r.Length/r.Spacing)).Select(i=>i*r.Spacing)
                .Append(r.Length).Union(edits).Order().Where(d=>!r.JunctionCuts.Any(j=>d>j.Start&&d<j.End));
            foreach(double d in cuts)
            {
                var a=r.Alignment.Offset(d,left);var b=r.Alignment.Offset(d,-right);
                sections.Add((new(a.X,-a.Y),new(b.X,-b.Y),d,$"P{sections.Count+1:00}  {Metric.Station(r.StartingStation+d)}",edits.Contains(d)));
            }
        }
        foreach(var mesh in meshes.OrderBy(m=>m.Type==ComponentType.Marking))
        {
            int count=mesh.Vertices.Count/4;
            IEnumerable<int> edge=mesh.PatchBoundary.Count>0?mesh.PatchBoundary:
                Enumerable.Range(0,count).Select(i=>4*i).Concat(Enumerable.Range(0,count).Reverse().Select(i=>4*i+1));
            var points=edge.Select(i=>new Point(mesh.Vertices[i].X,-mesh.Vertices[i].Y)).ToArray();
            if(points.Length<3)continue;
            var shape=new StreamGeometry();
            using(var ctx=shape.Open()){ctx.BeginFigure(points[0],true,true);ctx.PolyLineTo(points.Skip(1).ToArray(),true,false);}
            shape.Freeze();bounds.Union(shape.Bounds);
            shapes.Add((shape,mesh.Type switch{
                ComponentType.TrafficLane=>Brushes.Gainsboro,ComponentType.Marking=>Brushes.White,
                ComponentType.GreenStrip=>Brushes.DarkSeaGreen,ComponentType.Curb=>Brushes.SlateGray,
                ComponentType.Gutter=>Brushes.LightSteelBlue,_=>Brushes.WhiteSmoke}));
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        hits.Clear();
        double w=ActualWidth,h=ActualHeight;
        dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));
        if(bounds.IsEmpty||w<80||h<80)return;
        double scale=zoom*Math.Min(Math.Max(30,w-180)/Math.Max(.1,bounds.Width),Math.Max(30,h-130)/Math.Max(.1,bounds.Height));
        var transform=new Matrix(scale,0,0,scale,w/2+pan.X-scale*(bounds.X+bounds.Width/2),h/2+pan.Y-scale*(bounds.Y+bounds.Height/2));

        FormattedText Text(string text,Brush color)=>new(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),12,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.PushTransform(new MatrixTransform(transform));
        var line=new Pen(ink,.85/scale);
        foreach(var (shape,fill) in shapes)dc.DrawGeometry(fill,fill==Brushes.White?null:line,shape);
        dc.Pop();
        double length=Math.Pow(10,Math.Floor(Math.Log10(120/scale)));
        if(length*scale<24)length*=5;else if(length*scale<55)length*=2;
        dc.DrawRectangle(Brushes.White,null,new Rect(9,h-42,length*scale+20,38));
        dc.DrawLine(new Pen(ink,3),new(18,h-12),new(18+length*scale,h-12));
        dc.DrawText(Text($"{length:G4} m",ink),new(18,h-34));
        dc.DrawText(Text("N ↑",ink),new(w-42,12));
        if(axisPoints.Count==0)return;
        var axis=new Pen(Brushes.Firebrick,1){DashStyle=DashStyles.DashDot};

        var path=new StreamGeometry();
        using(var ctx=path.Open()){
            ctx.BeginFigure(transform.Transform(axisPoints[0]),false,false);
            foreach(var p in axisPoints.Skip(1))ctx.LineTo(transform.Transform(p),true,false);
        }
        dc.DrawGeometry(null,axis,path);




        var labels=new List<Rect>();
        foreach(var section in sections)
        {
            double d=section.Station;
            var a=transform.Transform(section.A);var b=transform.Transform(section.B);
            var extension=a-b;extension.Normalize();a+=14*extension;b-=14*extension;
            var color=d==selected?Brushes.Crimson:section.Edited?Brushes.DarkOrange:Brushes.SteelBlue;
            dc.DrawLine(new Pen(color,d==selected?2.5:1.3),a,b);
            dc.DrawEllipse(color,null,a,3,3);dc.DrawEllipse(color,null,b,3,3);
            var label=Text(section.Label,color);
            var v=a-b;v.Normalize();
            var box=Rect.Empty;
            foreach(var end in new[]{(a,v),(b,-v)})
            {
                double width=label.Width+10;
                var center=end.Item1+end.Item2*(7+Math.Abs(v.X)*width/2+Math.Abs(v.Y)*10);
                var rect=new Rect(center.X-width/2,center.Y-10,width,20);
                if(labels.Any(l=>l.IntersectsWith(rect))||rect.Left<0||rect.Right>w||rect.Top<0||rect.Bottom>h)continue;
                box=rect;labels.Add(rect);
                dc.DrawRoundedRectangle(Brushes.White,new Pen(color,.7),rect,3,3);
                dc.DrawText(label,new(rect.X+5,rect.Y+1));break;
            }
            hits.Add((a,b,box,d));
        }
    }
}
