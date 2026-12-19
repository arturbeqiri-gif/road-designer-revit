using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.Commands;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
using RoadDesigner.UI.Controls;
using RoadDesigner.UI.Views;
using Button = System.Windows.Controls.Button;

namespace RoadDesigner.Revit.Tests;

public sealed class PlanDeletionHostTest : IExternalApplication
{
    public Result OnStartup(UIControlledApplication app)
    {
        if(Environment.GetEnvironmentVariable("RD_PLAN_DELETE_REPORT")!=null)app.Idling+=Run;
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;

    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T match)yield return match;
            foreach(var nested in Children<T>(child))yield return nested;
        }
    }
    static string[] Geometry(Document doc,RoadDefinition road)=>RoadStore.Owned(doc,road)
        .Select(id=>ComponentOwnership.Signature(doc.GetElement(id))).Order(StringComparer.Ordinal).ToArray();

    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string report=Environment.GetEnvironmentVariable("RD_PLAN_DELETE_REPORT")!;
        void Log(string message)=>File.AppendAllText(report,message+Environment.NewLine);
        try{
            string fixture=Path.ChangeExtension(report,"rvt");
            var blank=ui.Application.NewProjectDocument(UnitSystem.Metric);
            try{
                using(var tx=new Transaction(blank,"Fixture level")){
                    tx.Start();var level=Level.Create(blank,0);
                    var type=new FilteredElementCollector(blank).OfClass(typeof(ToposolidType)).FirstElementId();
                    XYZ Ground(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(.01*x+.02*y));
                    Toposolid.Create(blank,new List<XYZ>{Ground(-60,-45),Ground(60,-45),Ground(60,45),Ground(-60,45)},type,level.Id);
                    tx.Commit();
                }
                blank.SaveAs(fixture);
            }finally{blank.Close(false);}
            var doc=ui.OpenAndActivateDocument(fixture).Document;
            Log("Revit "+ui.Application.VersionBuild+" / "+doc.PathName);
            RoadDefinition Road(string name,V2 start,V2 end,GeometryMode mode)=>new(){
                Name=name,GeometryMode=mode,Alignment=new(){Segments=[new(){Start=start,End=end}]},
                Profile=new(){Points=[new(){Station=0,Elevation=2},new(){Station=(end-start).Length,Elevation=2}]}};
            var a=Road("East-West",new(-40,0),new(40,0),GeometryMode.EditableFloors);
            var b=Road("South-North",new(0,-30),new(0,30),GeometryMode.DirectShape);
            b.Section=RoadDesigner.Core.CrossSection.TypicalSection.Preset("Pedestrian Road");
            b.Controls.Add(new(){Station=12,Left=true,Slope=-4,Before=5,After=5});
            var surface=RoadDesigner.Revit.Terrain.ToposolidSampler.DisplaySurface(doc);
            var along=ProfileGround.Along(surface,b);var across=ProfileGround.Across(surface,b,12);
            if(along.Any(p=>!p.IsAvailable)||across.Any(p=>!p.IsAvailable)||
                Math.Abs(along[0].Elevation+.6)>.001||Math.Abs(across[0].Elevation-(-.36+.01*across[0].Station))>.001)
                throw new Exception("Terrain profile does not match the fixture plane");
            var topo=(Toposolid)new FilteredElementCollector(doc).OfClass(typeof(Toposolid)).FirstElement();
            double initialVolume=topo.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble();
            var roads=new[]{a,b};
            foreach(var road in roads)RoadGenerator.Generate(doc,road);
            var baseline=roads.ToDictionary(r=>r.Id,r=>Geometry(doc,r));
            if(baseline.Values.Any(solids=>solids.Length==0))throw new Exception("Empty baseline");
            var junction=new JunctionDefinition{RoadAId=a.Id,RoadBId=b.Id,Center=new(0,0),CurbRadius=3,Setback=8};
            JunctionService.Apply(doc,junction);
            foreach(var item in RoadStore.All(doc)){
                if(item.Road.JunctionCuts.Count!=1||Geometry(doc,item.Road).SequenceEqual(baseline[item.Road.Id]))
                    throw new Exception("Missing physical trim on "+item.Road.Name);
            }
            var patch=JunctionStore.All(doc).Single().Definition.GeneratedState;
            var oldPatch=RoadStore.Owned(doc,patch).Select(id=>doc.GetElement(id).UniqueId).ToList();
            if(oldPatch.Count==0)throw new Exception("Missing intersection geometry");
            Log("Both roads trimmed. Opening the production road editor.");
            // Drive the same plan hit test and confirmation button used by an interactive edit.
            var dispatcher=Dispatcher.CurrentDispatcher;
            Exception? interactionError=null;
            bool clicked=false,refreshed=false;
            var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle,dispatcher){Interval=TimeSpan.FromMilliseconds(200)};
            timer.Tick+=(_,_)=>{
                var editor=PresentationSource.CurrentSources.Cast<PresentationSource>().Select(s=>s.RootVisual)
                    .OfType<RoadEditor>().SingleOrDefault(w=>w.IsVisible);
                if(editor==null)return;
                try{
                    if(clicked){refreshed=true;editor.Close();return;}
                    var buttons=Children<Button>(editor).ToList();
                    buttons.Single(x=>Equals(x.Content,"Plan")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    editor.UpdateLayout();
                    var plan=Children<TechnicalPlan>(editor).Single();
                    dispatcher.Invoke(()=>{},DispatcherPriority.Render);
                    if(!plan.OpenAt(new System.Windows.Point(plan.ActualWidth/2,plan.ActualHeight/2)))
                        throw new Exception("Could not pick centre intersection");
                    var remove=Children<Button>(editor).Single(x=>Equals(x.Content,"Remove intersection"));
                    if(!remove.IsVisible)throw new Exception("Plan did not select the intersection");
                    clicked=true;remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }catch(Exception ex){interactionError=ex;editor.Close();}
            };
            timer.Start();
            try{RoadCommand.Edit(ui,RoadStore.All(doc).Single(x=>x.Road.Id==a.Id).Road,"Preview");}
            finally{timer.Stop();}
            if(interactionError!=null)throw new Exception("Plan interaction failed",interactionError);
            if(!clicked||!refreshed)throw new Exception("Delete command did not refresh the editor");
            if(JunctionStore.All(doc).Count!=0||oldPatch.Any(uid=>doc.GetElement(uid)!=null))
                throw new Exception("Junction definition or solids survived deletion");
            var restored=RoadStore.All(doc);
            if(restored.Count!=2)throw new Exception("Missing restored road");
            foreach(var item in restored){
                var r=item.Road;
                if(r.JunctionCuts.Count!=0||!Geometry(doc,r).SequenceEqual(baseline[r.Id]))
                    throw new Exception("Actual solid geometry differs from the full baseline: "+r.Name);
                Log($"{r.Name}: {r.Length:F1} m, {baseline[r.Id].Length} component signatures restored.");
            }
            doc.Save();
            if(Math.Abs(topo.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble()-initialVolume)>.00001)
                throw new Exception("Terrain volume changed during road editing");
            Log("PASS: plan deletion restored both full road solids and removed junction geometry.");
        }catch(Exception ex){Log("FAIL: "+ex);}
    }
}
