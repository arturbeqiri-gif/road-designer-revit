using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.UI.Controls;

public sealed class RoadPreview:DockPanel
{
    public event Action? RefreshRequested;
    internal TechnicalPlan Plan => plan;
    public event Action<Guid,double>? StationPicked;
    readonly Dictionary<GeometryModel3D,double> markers=new();
    readonly CheckBox showSections=new(){Content="Profiles",VerticalAlignment=VerticalAlignment.Center};
    public int DisplayedMeshCount=>visual.Content is Model3DGroup group?group.Children.OfType<GeometryModel3D>().Count():0;
    public string PreviewMessage=>message.Text;
    readonly TechnicalPlan plan=new(){Visibility=Visibility.Collapsed};
    void Mode(bool technical)
    {
        plan.Visibility=technical?Visibility.Visible:Visibility.Collapsed;
        viewport.Visibility=technical?Visibility.Collapsed:Visibility.Visible;
        terrainToggle.Visibility=technical||road==null||terrain.Count==0?Visibility.Collapsed:Visibility.Visible;
        showSections.Visibility=technical||road==null?Visibility.Collapsed:Visibility.Visible;
        message.Visibility=technical?Visibility.Collapsed:Visibility.Visible;
    }
    readonly Viewport3D viewport=new(){ClipToBounds=true};
    readonly TextBlock message=new(){Margin=new(10),TextWrapping=TextWrapping.Wrap};
    readonly PerspectiveCamera camera=new(){FieldOfView=45,NearPlaneDistance=0.01,FarPlaneDistance=1000000};
    readonly ModelVisual3D visual=new();
    readonly CheckBox terrainToggle=new(){Content="Existing terrain",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,Margin=new(10)};
    Point3D target;double distance=100,yaw=-0.8,pitch=0.65;Point previous;bool orbit;
    RoadDefinition? road;IReadOnlyList<TerrainTriangle> terrain=[];bool showTerrain=true;
    GeometryModel3D? cachedGround;
    bool fitted;
    List<ComponentMesh>? scene;
    V3 sceneFocus;double sceneDistance;
    public RoadPreview()
    {
        Background=new SolidColorBrush(Color.FromRgb(232,237,243));
        var bar=new WrapPanel();SetDock(bar,Dock.Top);Children.Add(bar);
        Views.RoadEditor.Button(bar,"Refresh preview",()=>{if(RefreshRequested!=null){RefreshRequested();return;}if(road!=null)Update(road,terrain);else if(scene!=null)ShowScene(scene,sceneFocus,sceneDistance);});
        Views.RoadEditor.Button(bar,"Fit view",()=>{if(plan.Visibility==Visibility.Visible)plan.Fit();else Fit();});
        Views.RoadEditor.Button(bar,"Plan",()=>Mode(true));
        Views.RoadEditor.Button(bar,"3D",()=>Mode(false));
        plan.RoadPicked+=(id,d)=>StationPicked?.Invoke(id,d);
        var hint=new TextBlock{Text="Click a section to edit  ·  Grey dashes: trimmed road  ·  ◆ Intersection options",VerticalAlignment=VerticalAlignment.Center};
        hint.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=plan});bar.Children.Add(hint);
        terrainToggle.Checked+=(_,_)=>{showTerrain=true;if(road!=null)Update(road,terrain);};terrainToggle.Unchecked+=(_,_)=>{showTerrain=false;if(road!=null)Update(road,terrain);};bar.Children.Add(terrainToggle);
        bar.Children.Add(showSections);
        showSections.Click+=(_,_)=>{if(road!=null)Update(road,terrain);};
        viewport.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(VisualTreeHelper.HitTest(viewport,e.GetPosition(viewport)) is RayMeshGeometry3DHitTestResult hit&&
               hit.ModelHit is GeometryModel3D model&&markers.TryGetValue(model,out double d))
            {
                if(road!=null)StationPicked?.Invoke(road.Id,d);e.Handled=true;
            }
        };
        SetDock(message,Dock.Bottom);Children.Add(message);viewport.Camera=camera;viewport.Children.Add(visual);var host=new Grid();host.Children.Add(viewport);host.Children.Add(plan);Children.Add(host);
        viewport.MouseDown+=(_,e)=>{previous=e.GetPosition(this);orbit=true;viewport.CaptureMouse();};
        viewport.MouseUp+=(_,_)=>{orbit=false;viewport.ReleaseMouseCapture();};
        viewport.MouseMove+=(_,e)=>{var p=e.GetPosition(this);if(orbit){if(e.RightButton==MouseButtonState.Pressed||e.MiddleButton==MouseButtonState.Pressed){double scale=distance/Math.Max(ActualWidth,100);var right=new Vector3D(-Math.Sin(yaw),Math.Cos(yaw),0);var up=Vector3D.CrossProduct(right,camera.LookDirection);up.Normalize();target+=((previous.X-p.X)*right+(p.Y-previous.Y)*up)*scale;}else{yaw-=(p.X-previous.X)*0.008;pitch=Math.Clamp(pitch+(p.Y-previous.Y)*0.008,0.04,Math.PI/2-0.001);}SetCamera();}previous=p;};
        viewport.MouseWheel+=(_,e)=>{distance=Math.Clamp(distance*(e.Delta>0?0.85:1/0.85),1,200000);SetCamera();};
    }
    public void Update(RoadDefinition definition,IReadOnlyList<TerrainTriangle>? ground=null)
    {
        road=definition;scene=null;Mode(plan.Visibility==Visibility.Visible);if(ground!=null&&!ReferenceEquals(ground,terrain)){terrain=ground;cachedGround=null;}
        try
        {
            var meshes=CorridorBuilder.Build(definition);plan.SetScene(definition,meshes);var group=new Model3DGroup();group.Children.Add(new AmbientLight(Color.FromRgb(145,145,145)));group.Children.Add(new DirectionalLight(Colors.White,new(-0.4,-0.6,-1)));
            foreach(var m in meshes)
            {
                var geometry=new MeshGeometry3D();foreach(var p in m.Vertices)geometry.Positions.Add(new(p.X,p.Y,p.Z));foreach(var f in m.Faces){geometry.TriangleIndices.Add(f.A);geometry.TriangleIndices.Add(f.B);geometry.TriangleIndices.Add(f.C);}
                var brush=new SolidColorBrush(m.Type==Core.CrossSection.ComponentType.Marking?Colors.White:m.Type==Core.CrossSection.ComponentType.GreenStrip?Color.FromRgb(95,153,85):m.Type==Core.CrossSection.ComponentType.TrafficLane?Color.FromRgb(65,72,82):m.Type==Core.CrossSection.ComponentType.Curb?Color.FromRgb(210,212,215):Color.FromRgb(156,166,177));
                var material=new DiffuseMaterial(brush);group.Children.Add(new GeometryModel3D(geometry,material){BackMaterial=material});
            }
            if(showTerrain&&terrain.Count>0)
            {
                if(cachedGround==null)
                {
                var geometry=new MeshGeometry3D();int stride=Math.Max(1,(int)Math.Ceiling(terrain.Count/25000d));
                for(int i=0;i<terrain.Count;i+=stride){var t=terrain[i];foreach(var p in new[]{t.A,t.B,t.C}){geometry.TriangleIndices.Add(geometry.Positions.Count);geometry.Positions.Add(new(p.X,p.Y,p.Z));}}
                var material=new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(95,130,165,100)));cachedGround=new GeometryModel3D(geometry,material){BackMaterial=material};
                cachedGround.Freeze();
                }
                group.Children.Add(cachedGround);
            }
            markers.Clear();
            if(showSections.IsChecked==true)
            {
                var r=definition;
                var edited=r.Controls.Select(c=>c.Station).ToHashSet();
                var samples=Enumerable.Range(0,(int)Math.Ceiling(r.Length/r.Spacing)).Select(i=>i*r.Spacing).Append(r.Length).Union(edited);
                foreach(double d in samples)
                {
                    var g=new MeshGeometry3D();
                    foreach(bool left in new[]{true,false})
                    {
                        double offset=0;
                        foreach(var c in left?r.Section.Left:r.Section.Right)
                        {
                            var (a,b)=Core.CrossSection.Site.Heights(r,left,c,d);
                            int i=g.Positions.Count;
                            foreach(double v in new[]{Math.Max(0,d-.06),Math.Min(r.Length,d+.06)})
                            {
                                var x=r.Alignment.Offset(v,left?offset:-offset);
                                var y=r.Alignment.Offset(v,(left?1:-1)*(offset+c.Width));
                                double z=r.Profile.ElevationAt(v)+.035;
                                g.Positions.Add(new(x.X,x.Y,z+a));g.Positions.Add(new(y.X,y.Y,z+b));
                            }
                            foreach(int k in new[]{0,1,2,1,3,2})g.TriangleIndices.Add(i+k);
                            offset+=c.Width;
                        }
                    }
                    var mat=new EmissiveMaterial(edited.Contains(d)?Brushes.Orange:Brushes.DeepSkyBlue);
                    var model=new GeometryModel3D(g,mat){BackMaterial=mat};model.Freeze();
                    markers.Add(model,d);group.Children.Add(model);
                }
            }
            visual.Content=group;
            int missingGround=definition.Ground.Count(p=>!p.IsAvailable);
            message.Text="PREVIEW ONLY — Revit changes only with Apply to Revit. Left drag: orbit · Right drag: pan · Wheel: zoom"+(terrain.Count>25000?" · Terrain display subsampled":"")+(definition.PreservedComponentIds.Count>0?" · Protected manual components shown in their DESIGN position; inspect actual edits in Revit.":"");
            if(missingGround>0)message.Text+=$" · Existing ground unavailable at {missingGround} samples; the road uses the design profile.";
            if(!fitted)Fit();
        }
        catch(Exception ex){message.Text="Preview unavailable: "+ex.Message;visual.Content=null;plan.SetScene(null,[]);message.Visibility=Visibility.Visible;}
    }
    public void Fit()
    {
        if(road==null){if(scene!=null){target=new(sceneFocus.X,sceneFocus.Y,sceneFocus.Z);distance=sceneDistance;SetCamera();}return;}
        fitted=true;
        var points=Enumerable.Range(0,101).Select(i=>{double s=road.Length*i/100;var p=road.Alignment.At(s).Point;return new V3(p.X,p.Y,road.Profile.ElevationAt(s));}).ToArray();
        target=new((points.Min(p=>p.X)+points.Max(p=>p.X))/2,(points.Min(p=>p.Y)+points.Max(p=>p.Y))/2,(points.Min(p=>p.Z)+points.Max(p=>p.Z))/2);
        distance=Math.Max(20,Math.Max(points.Max(p=>p.X)-points.Min(p=>p.X),points.Max(p=>p.Y)-points.Min(p=>p.Y))*1.8);SetCamera();
    }
    public void Clear(string text){plan.SetScene(null,[]);visual.Content=null;scene=null;road=null;message.Text=text;}
    public void SetNotice(string text,bool warning=false){message.Text=text;message.Foreground=warning?Brushes.DarkRed:Brushes.DarkSlateGray;}
    public void ShowScene(IEnumerable<ComponentMesh> meshes,V3 focus,double fitDistance)
    {
        bool fit=scene==null||(sceneFocus-focus).Length>0.01;road=null;scene=meshes.ToList();terrainToggle.Visibility=Visibility.Collapsed;sceneFocus=focus;sceneDistance=fitDistance;
        plan.SetScene(null,scene);if(fit)plan.Fit();Mode(plan.Visibility==Visibility.Visible);
        var group=new Model3DGroup();group.Children.Add(new AmbientLight(Color.FromRgb(145,145,145)));group.Children.Add(new DirectionalLight(Colors.White,new(-0.4,-0.6,-1)));
        foreach(var m in scene)
        {
            var geometry=new MeshGeometry3D();foreach(var p in m.Vertices)geometry.Positions.Add(new(p.X,p.Y,p.Z));foreach(var f in m.Faces){geometry.TriangleIndices.Add(f.A);geometry.TriangleIndices.Add(f.B);geometry.TriangleIndices.Add(f.C);}
            var color=m.Type==Core.CrossSection.ComponentType.TrafficLane?Color.FromRgb(65,72,82):m.Type==Core.CrossSection.ComponentType.Curb?Color.FromRgb(210,212,215):Color.FromRgb(156,166,177);var material=new DiffuseMaterial(new SolidColorBrush(color));group.Children.Add(new GeometryModel3D(geometry,material){BackMaterial=material});
        }
        visual.Content=group;SetNotice("INTERSECTION PREVIEW — No model changes until Apply network. Left drag: orbit · Right drag: pan · Wheel: zoom. Terrain hidden in network view.");if(fit)Fit();
    }
    void SetCamera(){var offset=new Vector3D(Math.Cos(yaw)*Math.Cos(pitch),Math.Sin(yaw)*Math.Cos(pitch),Math.Sin(pitch))*distance;camera.Position=target+offset;camera.LookDirection=-offset;camera.UpDirection=new(0,0,1);}
}
