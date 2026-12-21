using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Junctions;

namespace RoadDesigner.UI.Controls;

public sealed class TechnicalPlan:FrameworkElement
{
    public event Action<Guid,double>? RoadPicked;
    public event Action<Guid>? JunctionPicked;
    public event Action<Guid>? ParkingPicked;
    public Func<V2,bool>? SelectPlanPoint { get; set; }
    public bool FitActiveRoad { get; set; }
    public Guid? SelectedParking { get; set; }
    public IReadOnlyList<RoadDefinition> Roads { get; set; } = [];
    public IReadOnlyList<JunctionDefinition> Junctions { get; set; } = [];
    public IReadOnlyList<(Guid Id,V2 Center,List<ComponentMesh> Meshes)> Patches { get; set; } = [];
    readonly List<(Rect Bounds,Guid Id)> junctionHits=[];
    readonly List<(Point Center,JunctionDefinition Definition)> markers=[];
    readonly List<(Point A,Point B,bool Trimmed)> rails=[];
    readonly List<(StreamGeometry Outline,Guid Id)> patchAreas=[];
    Matrix screenToWorld;
    readonly Dictionary<Guid,(List<ComponentMesh> Meshes,List<double> Stations)> neighborMeshes=[];
    public void InvalidateRoad(Guid id)=>neighborMeshes.Remove(id);
    Guid selectedRoad;
    readonly List<(Point A,Point B,Rect Label,Guid Road,double Station)> hits=[];
    readonly List<(StreamGeometry Shape,Brush Fill,Guid? Parking)> shapes=[];
    readonly List<(Point A,Point B,Guid Road,double Station,string Label,bool Edited,bool Trimmed)> sections=[];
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
            if(e.ChangedButton==MouseButton.Left)
            {
                var world=screenToWorld.Transform(last);
                if(SelectPlanPoint?.Invoke(new(world.X,-world.Y))==true||OpenParkingAt(world)||OpenAt(last)){
                    e.Handled=true;return;
                }
            }
            CaptureMouse();
        };
        MouseMove+=(_,e)=>{
            var p=e.GetPosition(this);
            if(IsMouseCaptured){pan+=p-last;last=p;InvalidateVisual();}
            Cursor=IsMouseCaptured?Cursors.SizeAll:SelectPlanPoint!=null?Cursors.Cross:Pick(p)!=null||junctionHits.Any(j=>j.Bounds.Contains(p))?Cursors.Hand:Cursors.Arrow;
        };
        MouseUp+=(_,_)=>ReleaseMouseCapture();
    }
    bool OpenParkingAt(Point mapped)
    {
        if(ParkingPicked==null)return false;
        foreach(var (shape,_,parking) in shapes)
            if(parking is { } id&&shape.FillContains(mapped)){ParkingPicked.Invoke(id);return true;}
        return false;
    }
    public bool OpenAt(Point p)
    {
        foreach(var hit in junctionHits) if(hit.Bounds.Contains(p)){JunctionPicked?.Invoke(hit.Id);return true;}
        if(Hit(p) is not {} section){
            var world=screenToWorld.Transform(p);
            foreach(var patch in patchAreas)
                if(patch.Outline.FillContains(world)){JunctionPicked?.Invoke(patch.Id);return true;}
            return false;
        }
        selectedRoad=section.Road;selected=section.Station;
        InvalidateVisual();RoadPicked?.Invoke(section.Road,section.Station);return true;
    }
    public double? Pick(Point p)=>Hit(p)?.Station;
    (Guid Road,double Station)? Hit(Point p)
    {
        double nearest=7;
        (Guid,double)? result=null;
        foreach(var h in hits)
        {
            if(h.Label.Contains(p))return (h.Road,h.Station);
            var v=h.B-h.A;
            double t=Math.Clamp(Vector.Multiply(p-h.A,v)/Math.Max(1e-12,v.LengthSquared),0,1);
            double distance=(p-(h.A+v*t)).Length;
            if(distance<nearest){nearest=distance;result=(h.Road,h.Station);}
        }
        return result;
    }
    public void Fit(){pan=default;zoom=1;InvalidateVisual();}
    public void SetScene(RoadDefinition? definition,IEnumerable<ComponentMesh> meshes)
    {
        bounds=Rect.Empty;shapes.Clear();hits.Clear();sections.Clear();
        rails.Clear();markers.Clear();junctionHits.Clear();patchAreas.Clear();
        if(definition==null){AddMeshes(meshes,default);InvalidateVisual();return;}
        Rect activeBounds=Rect.Empty;
        foreach(var r in Roads.Where(r=>r.Id!=definition.Id).Append(definition))
        {
            var shift=r.Origin.XY-definition.Origin.XY;
            Point Map(V2 point)=>new(point.X+shift.X,-point.Y-shift.Y);
            List<double> stations;
            if(r.Id==definition.Id){
                if(FitActiveRoad){
                    var contextBounds=bounds;
                    bounds=Rect.Empty;AddMeshes(meshes,shift);activeBounds=bounds;
                    bounds.Union(contextBounds);
                }else AddMeshes(meshes,shift);
                stations=CorridorBuilder.Stations(r);
            }
            else{
                if(!neighborMeshes.TryGetValue(r.Id,out var cached)){
                    cached=(CorridorBuilder.Build(r),CorridorBuilder.Stations(r));neighborMeshes.Add(r.Id,cached);
                }
                AddMeshes(cached.Meshes,shift);stations=cached.Stations;
            }
            var offsets=new List<double>{0};
            foreach(bool leftSide in new[]{true,false}){
                double offset=0;
                foreach(var component in leftSide?r.Section.Left:r.Section.Right){
                    offset+=component.Width*(leftSide?1:-1);offsets.Add(offset);
                }
            }
            bool Trimmed(double d)=>r.JunctionCuts.Any(j=>d>=j.Start && d<=j.End);
            for(int i=1;i<stations.Count;i++){
                double from=stations[i-1],to=stations[i];
                bool trimmed=Trimmed((from+to)/2);
                foreach(double offset in offsets){
                    if(!trimmed&&offset!=0)continue;
                    var start=Map(r.Alignment.Offset(from,offset));var end=Map(r.Alignment.Offset(to,offset));
                    bounds.Union(start);bounds.Union(end);rails.Add((start,end,trimmed));
                }
            }
            var edits=r.Controls.Select(c=>c.Station).ToHashSet();
            var distances=Enumerable.Range(0,(int)Math.Ceiling(r.Length/r.Spacing)).Select(i=>i*r.Spacing)
                .Append(r.Length).Union(edits).Order();
            int index=0;
            foreach(double d in distances){
                var start=Map(r.Alignment.Offset(d,offsets.Max()));var end=Map(r.Alignment.Offset(d,offsets.Min()));
                sections.Add((start,end,r.Id,d,$"{r.Name}  P{++index:00}  {Metric.Station(r.StartingStation+d)}",edits.Contains(d),Trimmed(d)));
            }
        }
        foreach(var patch in Patches) AddMeshes(patch.Meshes,patch.Center-definition.Origin.XY,patch.Id);
        foreach(var j in Junctions){
            var p=j.Center-definition.Origin.XY;markers.Add((new(p.X,-p.Y),j));
        }
        if(FitActiveRoad&&!activeBounds.IsEmpty)bounds=activeBounds;
        InvalidateVisual();
    }
    void AddMeshes(IEnumerable<ComponentMesh> meshes,V2 shift,Guid? junction=null)
    {
        foreach(var mesh in meshes.OrderBy(m=>m.Type==ComponentType.Marking))
        {
            int count=mesh.Vertices.Count/4;
            IEnumerable<int> edge=mesh.PatchBoundary.Count>0?mesh.PatchBoundary:
                Enumerable.Range(0,count).Select(i=>4*i).Concat(Enumerable.Range(0,count).Reverse().Select(i=>4*i+1));
            var points=edge.Select(i=>new Point(mesh.Vertices[i].X+shift.X,-mesh.Vertices[i].Y-shift.Y)).ToArray();
            if(points.Length<3)continue;
            var shape=new StreamGeometry();
            using(var ctx=shape.Open()){ctx.BeginFigure(points[0],true,true);ctx.PolyLineTo(points.Skip(1).ToArray(),true,false);}
            shape.Freeze();bounds.Union(shape.Bounds);
            if(junction.HasValue)patchAreas.Add((shape,junction.Value));
            shapes.Add((shape,mesh.Type switch{
                ComponentType.TrafficLane=>Brushes.Gainsboro,ComponentType.Marking=>Brushes.White,
                ComponentType.GreenStrip=>Brushes.DarkSeaGreen,ComponentType.Curb=>Brushes.SlateGray,
                ComponentType.Parking=>Brushes.PaleTurquoise,ComponentType.Gutter=>Brushes.LightSteelBlue,
                _=>Brushes.WhiteSmoke},mesh.Type==ComponentType.Parking?mesh.ComponentId:null));
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        hits.Clear();junctionHits.Clear();
        double w=ActualWidth,h=ActualHeight;
        dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));
        if(bounds.IsEmpty||w<80||h<80)return;
        double scale=zoom*Math.Min(Math.Max(30,w-180)/Math.Max(.1,bounds.Width),Math.Max(30,h-130)/Math.Max(.1,bounds.Height));
        var transform=new Matrix(scale,0,0,scale,w/2+pan.X-scale*(bounds.X+bounds.Width/2),h/2+pan.Y-scale*(bounds.Y+bounds.Height/2));

        screenToWorld=transform;screenToWorld.Invert();
        FormattedText Text(string text,Brush color)=>new(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),12,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.PushTransform(new MatrixTransform(transform));
        var line=new Pen(ink,.85/scale);
        foreach(var (shape,fill,parking) in shapes){
            bool selectedZone=parking.HasValue&&parking==SelectedParking;
            dc.DrawGeometry(selectedZone?Brushes.LightSkyBlue:fill,fill==Brushes.White?null:line,shape);
        }
        dc.Pop();
        double length=Math.Pow(10,Math.Floor(Math.Log10(120/scale)));
        if(length*scale<24)length*=5;else if(length*scale<55)length*=2;
        dc.DrawRectangle(Brushes.White,null,new Rect(9,h-42,length*scale+20,38));
        dc.DrawLine(new Pen(ink,3),new(18,h-12),new(18+length*scale,h-12));
        dc.DrawText(Text($"{length:G4} m",ink),new(18,h-34));
        dc.DrawText(Text("N ↑",ink),new(w-42,12));
        foreach(var rail in rails){
            var pen=new Pen(rail.Trimmed?Brushes.DarkGray:Brushes.Firebrick,1){DashStyle=rail.Trimmed?DashStyles.Dash:DashStyles.DashDot};
            dc.DrawLine(pen,transform.Transform(rail.A),transform.Transform(rail.B));
        }
        var labels=new List<Rect>();
        foreach(var section in sections)
        {
            double d=section.Station;
            var a=transform.Transform(section.A);var b=transform.Transform(section.B);
            var extension=a-b;extension.Normalize();a+=14*extension;b-=14*extension;
            var color=section.Trimmed?Brushes.Gray:d==selected&&selectedRoad==section.Road?Brushes.Crimson:section.Edited?Brushes.DarkOrange:Brushes.SteelBlue;
            dc.DrawLine(new Pen(color,d==selected&&selectedRoad==section.Road?2.5:1.3){DashStyle=section.Trimmed?DashStyles.Dash:DashStyles.Solid},a,b);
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
            hits.Add((a,b,box,section.Road,d));
        }
        foreach(var marker in markers){
            var p=transform.Transform(marker.Center);var label=Text("◆ "+marker.Definition.Name,Brushes.DarkCyan);
            var rect=new Rect(p.X+9,p.Y+9,label.Width+10,20);
            dc.DrawEllipse(Brushes.DarkCyan,null,p,4,4);junctionHits.Add((new Rect(p.X-4,p.Y-4,8,8),marker.Definition.Id));
            dc.DrawRoundedRectangle(Brushes.White,new Pen(Brushes.DarkCyan,1),rect,2,2);
            dc.DrawText(label,new(rect.X+4,rect.Y+2));junctionHits.Add((rect,marker.Definition.Id));
        }
    }
}
