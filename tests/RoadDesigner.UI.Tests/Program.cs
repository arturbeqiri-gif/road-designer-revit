using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.UI.Views;
using RoadDesigner.UI.Services;
using RoadDesigner.UI.ViewModels;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Corridor;

static class Program
{
    [STAThread] static int Main()
    {
        int failed=0,passed=0;var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        void Test(string name,Action action){try{action();Console.WriteLine("PASS "+name);passed++;}catch(Exception ex){Console.WriteLine("FAIL "+name+": "+ex);failed++;}}
        var road=new RoadDefinition{Alignment=new(){Segments=[new(){Start=new(0,0),End=new(100,0)}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=50,Elevation=12,CurveLength=20},new(){Station=100,Elevation=10}]},Ground=[new(){Station=0,Elevation=9},new(){Station=100,Elevation=11}]};
        var window=new RoadEditor(road,"Section");window.Show();window.UpdateLayout();
        IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject{for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T t)yield return t;foreach(var c in Children<T>(child))yield return c;}}
        Test("Section editing retains active row while preview updates",()=>
        {
            var grid=Children<DataGrid>(window).First(g=>g.Items.OfType<SectionComponent>().Any());var item=(SectionComponent)grid.Items[0];var view=(IEditableCollectionView)grid.Items;
            for(int i=0;i<20;i++){view.EditItem(item);item.Width=3.5+i*0.01;window.UpdateVisuals();window.UpdateLayout();if(!view.IsEditingItem)throw new Exception("Editor reset the active edit");view.CommitEdit();}
        });
        Test("Parking plan creates a zone from two picked stations and previews a different layout",()=>
        {
            var editor=new RoadEditor(road,"Parking");editor.Show();editor.UpdateLayout();
            try{
                Children<Button>(editor).Single(b=>Equals(b.Content,"+ Add parking zone")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(editor).Single();
                var pick=plan.SelectPlanPoint??throw new Exception("The parking plan did not enter station picking");
                pick(new(15,3));pick(new(55,3));
                var first=editor.Model.Road.ParkingZones.Single();
                if(first.Start!=15||first.End!=55||!first.Left||road.ParkingZones.Count!=0)
                    throw new Exception("Parking picks did not produce an independent left-side trial zone");
                var type=Children<ComboBox>(editor).Single(c=>c.Items.OfType<ParkingLayout>().Any());
                type.SelectedItem=ParkingLayout.Perpendicular;
                Children<Button>(editor).Single(b=>Equals(b.Content,"Update zone")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var updated=editor.Model.Road.ParkingZones.Single();
                if(updated.Id!=first.Id||updated.Layout!=ParkingLayout.Perpendicular||
                    !CorridorBuilder.Build(editor.Model.Road).Any(m=>m.Type==ComponentType.Parking))
                    throw new Exception("The edited parking layout was not saved to the segment draft");
            }finally{editor.Close();}
        });
        Test("Parking network selects a road in plan and sizes a zone from its stall count",()=>
        {
            var other=RoadJson.Clone(road);other.Id=Guid.NewGuid();other.Name="Second segment";other.Origin=new(0,40,0);
            var window=new ParkingWindow([road,other],[]);window.Show();window.UpdateLayout();
            try{
                var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(window).Single();
                if(plan.FitActiveRoad||plan.SelectPlanPoint?.Invoke(new(15,42))!=true)
                    throw new Exception("The network click did not select the other road");
                Children<Button>(window).Single(b=>Equals(b.Content,"+ Add parking zone")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                plan.SelectPlanPoint?.Invoke(new(15,3));
                var changed=window.EditedRoads.Single();
                var zone=changed.ParkingZones.Single();
                if(changed.Id!=other.Id||zone.Start!=15||zone.RequestedStalls!=3||
                    zone.End<37||zone.End>38||ParkingGeometry.StallCount(changed,zone)!=3)
                    throw new Exception("The selected segment or calculated end is wrong");
            }finally{window.Close();}
        });
        Test("An invalid parking draft allows switching segments and remains editable on return",()=>
        {
            var other=RoadJson.Clone(road);other.Id=Guid.NewGuid();other.Name="Second segment";other.Origin=new(0,40,0);
            var window=new ParkingWindow([road,other],[]);window.Show();window.UpdateLayout();
            try{
                var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(window).Single();
                plan.SelectPlanPoint?.Invoke(new(15,2));
                var add=Children<Button>(window).Single(b=>Equals(b.Content,"+ Add parking zone"));
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                plan.SelectPlanPoint?.Invoke(new(15,3));
                var count=(TextBox)Children<Label>(window).Single(l=>Equals(l.Content,"Stall count")).Target;
                count.Text="5000";
                var picker=Children<ComboBox>(window).Single(c=>c.Items.OfType<RoadDefinition>().Any());
                picker.SelectedIndex=1;
                if(((RoadDefinition)picker.SelectedItem).Id!=other.Id)throw new Exception("Invalid draft blocked switching roads");
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                plan.SelectPlanPoint?.Invoke(new(20,3));
                if(!window.EditedRoads.Any(r=>r.Id==other.Id&&r.ParkingZones.Count==1))
                    throw new Exception("A valid zone could not be added on the other road");
                picker.SelectedIndex=0;
                if(count.Text!="5000"||window.EditedRoads.Single(r=>r.Id==road.Id).ParkingZones.Single().RequestedStalls!=3)
                    throw new Exception("The invalid input or the last valid zone was lost");
            }finally{window.Close();}
        });
        Test("Library stores independent snapshots",()=>
        {
            string path=Path.Combine(Path.GetTempPath(),"RoadDesigner-UI-test-"+Guid.NewGuid());var library=new SectionLibrary(path);var section=TypicalSection.Preset("Urban Road");library.Save("My urban section",section);section.Left[0].Width=9;var loaded=library.Load().Single(p=>p.Name=="My urban section");if(loaded.Section.Left[0].Width!=3.5)throw new Exception("Library shares mutable section");
            library.Save("My urban section",TypicalSection.Preset("Rural Road"));if(library.Load().Count(p=>p.Name=="My urban section")!=1)throw new Exception("Duplicate preset");
        });
        Test("Source road remains unchanged before explicit apply",()=>{if(road.Section.Left[0].Width!=3.5||road.Profile.Points[1].Elevation!=12)throw new Exception("Source was mutated by preview");});
        Test("Editor preserves both output modes",()=>{foreach(var mode in Enum.GetValues<GeometryMode>()){var copy=RoadJson.Clone(road);copy.GeometryMode=mode;var editor=new RoadEditor(copy,"Alignment");editor.Show();editor.UpdateLayout();var selector=Children<ComboBox>(editor).Single(c=>c.Items.OfType<GeometryMode>().Any());if(editor.Model.Road.GeometryMode!=mode||(GeometryMode)selector.SelectedItem!=mode)throw new Exception("Output mode was forced or unavailable");editor.Close();}});
        var tab=Children<TabControl>(window).First();tab.SelectedIndex=1;window.UpdateLayout();
        Test("Profile row edits do not replace table items",()=>{var grid=Children<DataGrid>(window).Single(g=>g.Items.OfType<ProfileRow>().Any());var row=(ProfileRow)grid.Items[1];var view=(IEditableCollectionView)grid.Items;view.EditItem(row);row.Elevation=13;window.UpdateVisuals();if(!ReferenceEquals(grid.Items[1],row)||!view.IsEditingItem)throw new Exception("Profile row replaced");view.CommitEdit();});
        Test("Missing terrain leaves profile/table gaps and preserves design",()=>
        {
            var copy=RoadJson.Clone(road);copy.Ground=[new(){Station=0,Elevation=10},new(){Station=50,IsAvailable=false},new(){Station=100,Elevation=11}];
            if(ProfileRow.GroundAt(copy,25)!=null||ProfileRow.GroundAt(copy,50)!=null||ProfileRow.GroundAt(copy,75)!=null||ProfileRow.GroundAt(copy,0)!=10||ProfileRow.GroundAt(copy,100)!=11)throw new Exception("Missing ground was interpolated");
            var editor=new RoadEditor(copy,"Profile");editor.Show();editor.UpdateLayout();editor.UpdateVisuals();if(Children<Button>(editor).Any(b=>Equals(b.Content,"From terrain")))throw new Exception("Terrain initialization is still exposed");if(editor.Model.Road.Profile.Points[1].Elevation!=12)throw new Exception("Terrain gaps replaced the design");editor.Close();
        });
        Test("Invalid section input stays inside the editor",()=>{window.Model.Road.Section.Left[0].Width=double.NaN;window.UpdateVisuals();window.UpdateLayout();window.Model.Road.Section.Left[0].Width=3.5;window.UpdateVisuals();});
        void Capture(string name){window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));string path=Path.Combine(Environment.CurrentDirectory,"artifacts");Directory.CreateDirectory(path);using var output=File.Create(Path.Combine(path,name));encoder.Save(output);}
        Test("Section screenshot",()=>{tab.SelectedIndex=2;Capture("section-editor.png");});
        Test("3D viewer renders valid corridor",()=>{tab.SelectedIndex=3;window.UpdateVisuals();window.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);Capture("road-preview.png");});
        Test("Technical plan picks a section and edits a local slope",()=>{
            Children<Button>(window).Single(b=>b.Content?.ToString()=="Plan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);
            Capture("technical-plan.png");
            var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(window).Single();
            var d=plan.Pick(new Point(plan.ActualWidth/2,plan.ActualHeight/2));
            if(d!=50)throw new Exception($"Expected station 50, found {d}");
            var dialog=new StationEditor(window.Model.Road,d.Value){Owner=window};dialog.Show();dialog.UpdateLayout();
            Children<TextBox>(dialog).First().Text="-5";
            if(!dialog.Result.Any(p=>p.Left&&p.Slope==-5&&p.Station==50)||window.Model.Road.Controls.Count!=0)throw new Exception("Draft isolation failed");
            dialog.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(dialog);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create("artifacts/technical-section.png"))encoder.Save(output);
            dialog.Close();
            bool saved=false;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var editor=window.OwnedWindows.OfType<StationEditor>().SingleOrDefault();
                if(editor==null)return;
                try{
                    Children<TextBox>(editor).First().Text="-4";
                    Children<Button>(editor).Single(b=>b.Content?.ToString()=="Save section").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    saved=true;
                }finally{if(editor.IsVisible)editor.Close();}
            }));
            plan.OpenAt(new Point(plan.ActualWidth/2,plan.ActualHeight/2));
            if(!saved||!window.Model.Road.Controls.Any(p=>p.Left&&p.Station==50&&p.Slope==-4))throw new Exception("Section did not save");
            window.Model.Undo();
            if(window.Model.Road.Controls.Count!=0)throw new Exception("Section undo failed");
        });
        Test("Library-only editor requires no Revit road",()=>{var editor=new RoadEditor(road,"Section",true);editor.Show();editor.UpdateLayout();editor.UpdateVisuals();editor.Close();});
        Test("T-junction preview does not mutate source roads",()=>
        {
            var trunk=RoadJson.Clone(road);trunk.Id=Guid.NewGuid();trunk.TerrainUniqueId="terrain";trunk.Alignment.Segments=[new(){Start=new(-100,0),End=new(100,0)}];trunk.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=200,Elevation=10}];
            var branch=RoadJson.Clone(trunk);branch.Id=Guid.NewGuid();branch.Name="Branch";branch.Alignment.Segments=[new(){Start=new(0,0),End=new(0,100)}];branch.Profile.Points=[new(){Station=0,Elevation=11},new(){Station=100,Elevation=12}];
            var editor=new JunctionEditor([trunk,branch],[],trunk.Id,branch.Id);editor.Show();editor.UpdateLayout();if(!editor.Rebuild()||editor.CurrentPlan?.Junctions.Single().ArmCount!=3)throw new Exception("No valid T preview");if(branch.Profile.Points[0].Elevation!=11||trunk.JunctionCuts.Count!=0)throw new Exception("Source road mutated");
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(editor);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));Directory.CreateDirectory("artifacts");using(var output=File.Create("artifacts/junction-preview.png"))encoder.Save(output);editor.Close();
        });
        Test("A new branch at a saved T junction previews four arms in one junction",()=>
        {
            var trunk=RoadJson.Clone(road);trunk.Id=Guid.NewGuid();
            trunk.Alignment.Segments=[new(){Start=new(-100,0),End=new(100,0)}];
            trunk.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=200,Elevation=10}];
            var north=RoadJson.Clone(trunk);north.Id=Guid.NewGuid();north.Name="North";
            north.Alignment.Segments=[new(){Start=new(0,0),End=new(0,100)}];
            north.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=100,Elevation=10}];
            var south=RoadJson.Clone(north);south.Id=Guid.NewGuid();south.Name="South";
            south.Alignment.Segments=[new(){Start=new(0,-100),End=new(0,0)}];
            var saved=new JunctionDefinition{RoadAId=trunk.Id,RoadBId=north.Id,CurbRadius=3,Setback=5};
            var editor=new JunctionEditor([trunk,north,south],[saved],trunk.Id,south.Id);
            editor.Show();editor.UpdateLayout();
            if(!editor.Rebuild()||editor.CurrentPlan?.Junctions.Single() is not { } plan||
                plan.ArmCount!=4||plan.Definition.Id!=saved.Id||plan.Definition.CurbRadius!=3||
                !plan.Definition.ContainsRoad(south.Id)||editor.DisplayedPreviewMeshCount==0)
                throw new Exception("The added branch was not previewed with the saved intersection");
            if(saved.AdditionalRoadIds.Count!=0||south.JunctionCuts.Count!=0)
                throw new Exception("Preview mutated the source definitions");
            editor.Close();
        });
        Test("Junction output choice is a draft until applied",()=>
        {
            var trunk=RoadJson.Clone(road);trunk.Id=Guid.NewGuid();trunk.TerrainUniqueId="terrain";trunk.GeometryMode=GeometryMode.DirectShape;trunk.Alignment.Segments=[new(){Start=new(-100,0),End=new(100,0)}];trunk.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=200,Elevation=10}];
            var branch=RoadJson.Clone(trunk);branch.Id=Guid.NewGuid();branch.Alignment.Segments=[new(){Start=new(0,0),End=new(0,100)}];branch.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=100,Elevation=10}];
            var editor=new JunctionEditor([trunk,branch],[],trunk.Id,branch.Id);editor.Show();editor.UpdateLayout();var selector=Children<ComboBox>(editor).Single(c=>c.Items.OfType<GeometryMode>().Any());
            foreach(var mode in Enum.GetValues<GeometryMode>()){selector.SelectedItem=mode;if(!editor.Rebuild()||editor.CurrentPlan?.Junctions.Single().Definition.OutputMode!=mode)throw new Exception("Junction output choice was lost");}
            if(trunk.GeometryMode!=GeometryMode.DirectShape||branch.GeometryMode!=GeometryMode.DirectShape)throw new Exception("Preview changed source output modes");editor.Close();
        });
        Test("Mixed road sections render a valid junction preview",()=>
        {
            var trunk=RoadJson.Clone(road);trunk.Id=Guid.NewGuid();trunk.TerrainUniqueId="terrain";trunk.Alignment.Segments=[new(){Start=new(-100,0),End=new(100,0)}];trunk.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=200,Elevation=10}];
            var branch=RoadJson.Clone(trunk);branch.Id=Guid.NewGuid();branch.Section=TypicalSection.Preset("Rural Road");branch.Alignment.Segments=[new(){Start=new(0,0),End=new(0,100)}];branch.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=100,Elevation=10}];
            var definition=new JunctionDefinition{RoadAId=trunk.Id,RoadBId=branch.Id,Center=new(0,0),CurbRadius=3,Setback=5};var editor=new JunctionEditor([trunk,branch],[definition],trunk.Id,branch.Id);editor.Show();editor.UpdateLayout();
            if(!editor.Rebuild()||editor.CurrentPlan==null||editor.DisplayedPreviewMeshCount==0||editor.PreviewMessage.Contains("CONTEXT ONLY"))throw new Exception("Mixed section preview failed");
            if(branch.Section.Left.Count!=2||trunk.Section.Left.Count!=3||trunk.JunctionCuts.Count!=0)throw new Exception("Preview changed the source sections");
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(editor);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));Directory.CreateDirectory("artifacts");using(var output=File.Create("artifacts/mixed-junction-preview.png"))encoder.Save(output);editor.Close();
        });
        Test("Screenshot curved junction previews with 3m distance",()=>
        {
            var trunk=new RoadDefinition{Name="Curved main",TerrainUniqueId="terrain",Alignment=new(){Segments=[new(){Start=new(0,0),End=new(40,0),Center=new(20,0),Sweep=-Math.PI}]}};trunk.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=trunk.Length,Elevation=10.3}];var hit=trunk.Alignment.At(25.102).Point;var d=new RoadDesigner.Core.Geometry.V2(1,1).Unit;var start=hit-d*11.552;var end=hit+d*60;
            var branch=new RoadDefinition{Name="Branch",TerrainUniqueId="terrain",Alignment=new(){Segments=[new(){Start=start,End=end}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(end-start).Length,Elevation=10.5}]}};
            var editor=new JunctionEditor([trunk,branch],[],trunk.Id,branch.Id);editor.Show();editor.UpdateLayout();var distance=Children<TextBox>(editor).Single(t=>t.Text=="25");distance.Text="3";if(!editor.Rebuild()||editor.DisplayedPreviewMeshCount==0)throw new Exception("Curved junction preview is blank");
            var auto=Children<CheckBox>(editor).Single(c=>c.Content?.ToString()?.StartsWith("Automatically fit")==true);auto.IsChecked=false;if(editor.Rebuild()||editor.DisplayedPreviewMeshCount==0||!editor.PreviewMessage.Contains("CONTEXT ONLY"))throw new Exception("Invalid parameters cleared road context");
            auto.IsChecked=true;var refresh=Children<Button>(editor).Single(b=>b.Content?.ToString()=="Refresh preview");refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(editor.CurrentPlan==null||editor.DisplayedPreviewMeshCount==0)throw new Exception("Refresh did not rebuild the intersection");
            if(branch.Profile.Points.Count!=2||branch.JunctionCuts.Count!=0)throw new Exception("Preview mutated the source definition");Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);
            var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(editor);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));Directory.CreateDirectory("artifacts");using(var output=File.Create("artifacts/curved-junction-preview.png"))encoder.Save(output);editor.Close();
        });
        Test("Plan opens trimmed neighbor station with its own grade and edits",()=>{
            var neighbor=RoadJson.Clone(road);neighbor.Id=Guid.NewGuid();neighbor.Name="Parallel road";
            neighbor.Section=TypicalSection.Preset("Pedestrian Road");
            neighbor.Origin=new(0,35,0);neighbor.JunctionCuts.Add(new(){JunctionId=Guid.NewGuid(),Start=42,End=58});
            var editor=new RoadEditor(road,"Preview",neighbors:[neighbor]);editor.Show();editor.UpdateLayout();
            Children<Button>(editor).Single(b=>Equals(b.Content,"Plan")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);
            var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(editor).Single();
            var point=Enumerable.Range(0,(int)plan.ActualHeight/2)
                .Select(y=>new Point(plan.ActualWidth/2,y)).First(p=>plan.Pick(p)==50);
            bool opened=false;
            editor.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var dialog=editor.OwnedWindows.OfType<StationEditor>().Single();
                opened=dialog.Title.Contains("Parallel road");
                Children<TextBox>(dialog).First().Text="-4";
                var save=Children<Button>(dialog).Single(b=>Equals(b.Content,"Save section"));if(save.IsEnabled)save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));else dialog.Close();
            }));
            plan.OpenAt(point);
            if(!opened||!editor.EditedNeighbors.Contains(neighbor.Id)||editor.Model.Road.Controls.Any()||neighbor.Controls.Single().Slope!=-4)
                throw new Exception("Section edit routed to wrong road");
            editor.Close();
        });
        Test("Pedestrian branch section shows terrain, the crossing profile and both slope controls",()=>{
            var branch=RoadJson.Clone(road);branch.Id=Guid.NewGuid();branch.Name="Pedestrian branch";
            branch.Section=TypicalSection.Preset("Pedestrian Road");
            branch.Alignment.Segments=[new(){Start=new(50,-100),End=new(50,0)}];
            var ground=new RoadDesigner.Core.Geometry.TerrainSurface([
                new(new(-100,-150,9),new(150,-150,10),new(150,100,12)),
                new(new(-100,-150,9),new(150,100,12),new(-100,100,11))]);
            var dialog=new StationEditor(branch,100,[road],ground);dialog.Show();dialog.UpdateLayout();
            var slopes=Children<CheckBox>(dialog).Where(c=>c.Content?.ToString()?.EndsWith("Sidewalk")==true).ToList();
            if(slopes.Count!=2||slopes.Any(c=>!c.IsVisible))throw new Exception("Missing branch controls");
            var charts=Children<Canvas>(dialog).ToList();
            if(charts.Count!=2||charts.Any(chart=>!Children<System.Windows.Shapes.Line>(chart).Any(l=>l.Stroke==Brushes.ForestGreen)))
                throw new Exception("Missing terrain in cross section or reference profile");
            var bitmap=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(dialog);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create("artifacts/pedestrian-branch-terrain.png"))encoder.Save(output);
            dialog.Close();
        });
        Test("Steep curved junction preview enables Apply and displays a grading warning",()=>{
            var roads=RoadJson.Read<List<RoadDefinition>>(File.ReadAllText("tests/RoadDesigner.Core.Tests/Fixtures/CurvedSteepJunction.json"));
            var hit=JunctionFinder.Find(roads[0],roads[1]).Single();
            var j=new JunctionDefinition{RoadAId=roads[0].Id,RoadBId=roads[1].Id,Center=hit.Center,CurbRadius=3,Setback=10};
            var editor=new RoadDesigner.UI.Views.JunctionEditor(roads,[j],roads[0].Id,roads[1].Id);
            editor.Show();editor.UpdateLayout();
            if(!editor.Rebuild()||editor.CurrentPlan==null||editor.DisplayedPreviewMeshCount==0)
                throw new Exception("Steep junction is still blocked");
            if(!Children<Button>(editor).Single(b=>Equals(b.Content,"Apply network to Revit")).IsEnabled||
               !Children<TextBlock>(editor).Any(t=>t.Text.Contains("STEEP SURFACE WARNING")))
                throw new Exception("Missing Apply action or visible warning");
            editor.Close();
        });
        Test("Mixed pedestrian branch preview has rounded band ends and gutter returns",()=>{
            var main=RoadJson.Clone(road);main.Profile.Points.ForEach(p=>p.Elevation=10);
            foreach(var side in new[]{main.Section.Left,main.Section.Right})Site.Insert(side,true);
            var branch=RoadJson.Clone(main);branch.Id=Guid.NewGuid();branch.Name="Pedestrian branch";
            branch.Section=TypicalSection.Preset("Pedestrian Road");
            branch.Alignment.Segments=[new(){Start=new(50,0),End=new(50,60)}];
            branch.Profile.Points=[new(){Station=0,Elevation=10},new(){Station=60,Elevation=11}];
            var j=new JunctionDefinition{RoadAId=main.Id,RoadBId=branch.Id,Center=new(50,0),CurbRadius=3,Setback=5};
            var editor=new JunctionEditor([main,branch],[j],main.Id,branch.Id);editor.Show();editor.UpdateLayout();
            if(!editor.Rebuild())throw new Exception("Mixed rounded junction unavailable");
            var meshes=editor.CurrentPlan!.Junctions.Single().Meshes;
            if(meshes.Count(m=>m.Component.Contains("rounded end"))!=4||
               meshes.Count(m=>m.Type==ComponentType.Gutter)!=3)throw new Exception("Missing rounded caps or gutters");
            Children<Button>(editor).Single(b=>Equals(b.Content,"Plan")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);
            var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(editor);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create("artifacts/rounded-caps-preview.png"))encoder.Save(output);
            editor.Close();
        });
        Test("Section directly requests road generation",()=>{
            var w=new RoadEditor(road,"Preview");
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var plan=Children<RoadDesigner.UI.Controls.TechnicalPlan>(w).Single();
                Children<Button>(w).Single(b=>b.Content?.ToString()=="Plan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                w.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);
                w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=w.OwnedWindows.OfType<StationEditor>().Single();
                    Children<TextBox>(dialog).First().Text="-6";
                    Children<Button>(dialog).Single(b=>b.Content?.ToString()=="Apply road to Revit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                plan.OpenAt(new Point(plan.ActualWidth/2,plan.ActualHeight/2));
                if(w.IsVisible)w.Close();
            }));
            if(w.ShowDialog()!=true||!w.Generate||w.Model.Road.Controls.Single().Slope!=-6)throw new Exception("Apply did not reach Revit command");
        });
        window.Close();app.Shutdown();Console.WriteLine($"{passed} passed; {failed} failed");return failed==0?0:1;
    }
}
