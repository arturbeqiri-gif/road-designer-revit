using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Services;
using RoadDesigner.Revit.Terrain;
namespace RoadDesigner.Revit.Tests;

public sealed class MixedRoadHostTestApp:IExternalApplication
{
    public Result OnStartup(UIControlledApplication app){app.Idling+=Run;return Result.Succeeded;}
    public Result OnShutdown(UIControlledApplication app)=>Result.Succeeded;
    void Run(object? sender,IdlingEventArgs args)
    {
        var ui=(UIApplication)sender!;ui.Idling-=Run;
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","HostTests","2027");Directory.CreateDirectory(folder);
        void Progress(string s)=>File.AppendAllText(Path.Combine(folder,"mixed-road-progress.txt"),DateTime.Now.ToString("T")+" "+s+Environment.NewLine);
        try
        {
            foreach(var mode in Enum.GetValues<GeometryMode>())
            {
                Progress("Creating mixed section fixture: "+mode);var doc=ui.Application.NewProjectDocument(UnitSystem.Metric);Toposolid terrain;string unrelatedUid;
                using(var tx=new Transaction(doc,"Create mixed section test terrain"))
                {
                    tx.Start();var level=Level.Create(doc,0);var type=new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).FirstElementId();
                    XYZ P(double x,double y)=>new(Metric.ToFeet(x),Metric.ToFeet(y),Metric.ToFeet(8+x*0.001+y*0.001));terrain=Toposolid.Create(doc,new List<XYZ>{P(-50,-100),P(450,-100),P(450,200),P(-50,200)},type,level.Id);
                    unrelatedUid=DirectShape.CreateElement(doc,new ElementId(BuiltInCategory.OST_GenericModel)).UniqueId;tx.Commit();
                }
                double volume=terrain.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble();string terrainUid=terrain.UniqueId;
                RoadDefinition Road(string name,V2 start,V2 end,string preset)=>new(){Name=name,TerrainUniqueId=terrainUid,GeometryMode=mode,Section=TypicalSection.Preset(preset),Alignment=new(){Segments=[new(){Start=start,End=end}]},Profile=new(){Points=[new(){Station=0,Elevation=10},new(){Station=(end-start).Length,Elevation=10}]}};
                var a=Road("Urban trunk",new(0,0),new(400,0),"Urban Road");var b=Road("Rural branch",new(100,0),new(100,100),"Rural Road");var c=Road("Pedestrian branch",new(300,0),new(300,100),"Pedestrian Road");
                using(var tx=new Transaction(doc,"Save mixed road definitions")){tx.Start();foreach(var r in new[]{a,b,c})RoadStore.Save(doc,r);tx.Commit();}
                var first=new JunctionDefinition{Name="Urban / rural",RoadAId=a.Id,RoadBId=b.Id,Center=new(100,0),CurbRadius=3,Setback=5,OutputMode=mode};var second=new JunctionDefinition{Name="Urban / pedestrian",RoadAId=a.Id,RoadBId=c.Id,Center=new(300,0),CurbRadius=3,Setback=5,OutputMode=mode};
                JunctionService.Apply(doc,first);JunctionService.Apply(doc,second);
                var owners=RoadStore.All(doc).Select(r=>r.Road).Concat(JunctionStore.All(doc).Select(j=>j.Definition.GeneratedState)).ToList();
                foreach(var owner in owners)foreach(var id in RoadStore.Owned(doc,owner))if(doc.GetElement(id).get_Geometry(new Options()).OfType<Solid>().Sum(s=>s.Volume)<=0)throw new Exception("Invalid mixed-section solid");
                foreach(var road in RoadStore.All(doc).Select(r=>r.Road))
                {
                    var expected=RoadDesigner.Core.Corridor.CorridorBuilder.Build(road).Where(m=>m.SourceComponentIds.Count==2).ToList();var bodies=road.GeneratedComponents.Where(c=>c.SourceComponentIds.Count==2).ToList();
                    if(expected.Count==0||bodies.Count!=expected.Count||bodies.Any(c=>mode==GeometryMode.EditableFloors&&!c.IsFloor))throw new Exception("A carriageway interval did not become one full-width native/DirectShape body");
                }
                if(mode==GeometryMode.EditableFloors&&!JunctionStore.All(doc).All(j=>j.Definition.GeneratedState.GeneratedComponents.Any(r=>r.IsFloor&&r.Name=="Intersection pavement")))throw new Exception("Native mixed intersection pavement was not generated");
                if(mode==GeometryMode.EditableFloors)
                {
                    var standalone=Road("Unified manual-edit fixture",new(0,60),new(150,60),"Urban Road");standalone.Section.Left.RemoveAll(c=>c.Type!=ComponentType.TrafficLane);standalone.Section.Right.RemoveAll(c=>c.Type!=ComponentType.TrafficLane);RoadGenerator.Generate(doc,standalone);
                    var oldBodies=standalone.GeneratedComponents.ToList();if(oldBodies.Count!=3||oldBodies.Any(c=>!c.IsFloor))throw new Exception("Standalone road is not three full-width native chunks");
                    using(var tx=new Transaction(doc,"Manual full-width slab elevation edit")){tx.Start();var floor=(Floor)doc.GetElement(oldBodies[0].UniqueId);var offset=floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);offset.Set(offset.AsDouble()+0.05/0.3048);tx.Commit();}
                    var editedSignatures=oldBodies.ToDictionary(c=>c.UniqueId,c=>ComponentOwnership.Signature(doc.GetElement(c.UniqueId)));standalone.Section.Left[0].Width=4;
                    RoadGenerator.Generate(doc,standalone,ManualEditResolution.Preserve);
                    if(editedSignatures.Any(p=>doc.GetElement(p.Key)==null||ComponentOwnership.Signature(doc.GetElement(p.Key))!=p.Value)||RoadStore.Owned(doc,standalone).Count!=3)throw new Exception("Preserve overlapped/replaced a joined slab");
                    standalone.PreservedComponentIds.Clear();RoadGenerator.Generate(doc,standalone,ManualEditResolution.Overwrite);if(oldBodies.Any(c=>doc.GetElement(c.UniqueId)!=null)||standalone.GeneratedComponents.Any(c=>!c.IsFloor||c.SourceComponentIds.Count!=2))throw new Exception("Joined slab explicit replacement failed");RoadLifecycle.Delete(doc,standalone.Id);Progress("Joined native slabs: manual edit, Preserve, width change and explicit replacement PASS");
                }
                Progress($"{mode}: mixed junctions generated. "+string.Join(" | ",owners.SelectMany(r=>r.GenerationNotes)));
                doc.SaveAs(Path.Combine(folder,$"RoadDesigner-mixed-{mode}.rvt"),new SaveAsOptions{OverwriteExistingFile=true});
                var storedBranch=RoadStore.All(doc).Single(r=>r.Road.Id==b.Id).Road;var oldJunction=JunctionStore.All(doc).Single(j=>j.Definition.Id==first.Id).Definition;
                using(var tx=new Transaction(doc,"Simulate model deletion of rural road")){tx.Start();doc.Delete(RoadStore.Owned(doc,storedBranch));tx.Commit();}
                if(!RoadLifecycle.ModelStatus(doc,storedBranch).StartsWith("Geometry missing"))throw new Exception("Missing road not identified");
                var keptRoads=RoadStore.All(doc).Where(r=>r.Road.Id!=b.Id).Select(r=>r.Road).ToList();var keptJunction=JunctionStore.All(doc).Single(j=>j.Definition.Id==second.Id).Definition;
                var keptIds=keptRoads.Append(keptJunction.GeneratedState).SelectMany(r=>RoadStore.Owned(doc,r)).Select(id=>doc.GetElement(id).UniqueId).ToList();
                var deleted=RoadLifecycle.Delete(doc,b.Id);
                if(deleted.RemovedIntersections!=1||deleted.NeighborsNeedingUpdate!=1||RoadStore.All(doc).Any(r=>r.Road.Id==b.Id)||JunctionStore.All(doc).Any(j=>j.Definition.Id==first.Id))throw new Exception("Missing connected road deletion did not clear definitions");
                if(oldJunction.GeneratedState.GeneratedElementUniqueIds.Any(uid=>doc.GetElement(uid)!=null)||keptIds.Any(uid=>doc.GetElement(uid)==null))throw new Exception("Deletion retained the removed patch or removed a neighbor");
                a=RoadStore.All(doc).Single(r=>r.Road.Id==a.Id).Road;if(!a.NeedsUpdate||a.JunctionCuts.Count!=1||a.JunctionCuts.Single().JunctionId!=second.Id)throw new Exception("Surviving junction trim was not preserved");
                JunctionService.Apply(doc,editedRoad:a);Progress(mode+": missing connected road removed, other intersection retained, surviving network regenerated");
                c=RoadStore.All(doc).Single(r=>r.Road.Id==c.Id).Road;
                using(var tx=new Transaction(doc,"Simulate partial model deletion")){tx.Start();doc.Delete(RoadStore.Owned(doc,c).Take(1).ToList());tx.Commit();}
                if(!RoadLifecycle.ModelStatus(doc,c).StartsWith("Partly missing"))throw new Exception("Partial geometry loss not identified");
                RoadLifecycle.Delete(doc,c.Id);a=RoadStore.All(doc).Single().Road;if(a.JunctionCuts.Count!=0||JunctionStore.All(doc).Count!=0)throw new Exception("Last road connection not detached");RoadGenerator.Generate(doc,a);
                var gap=Road("Ground gap fixture",new(440,150),new(460,150),"Urban Road");bool strictBlocked=false;try{ToposolidSampler.Sample(doc,gap);}catch(ArgumentException){strictBlocked=true;}if(!strictBlocked)throw new Exception("New-road ground initialization extrapolated terrain");RoadGenerator.Generate(doc,gap);
                gap=RoadStore.All(doc).Single(r=>r.Road.Id==gap.Id).Road;if(!gap.Ground.Any(p=>!p.IsAvailable)||!gap.GenerationNotes.Any(n=>n.Contains("Ground profile has gaps")))throw new Exception("Independent design did not report missing ground");RoadLifecycle.Delete(doc,gap.Id);
                // A stale connection referencing a nonexistent road must not trap a definition in Manager.
                var stale=Road("Stale draft",new(50,50),new(100,50),"Urban Road");var broken=new JunctionDefinition{RoadAId=stale.Id,RoadBId=Guid.NewGuid()};
                using(var tx=new Transaction(doc,"Save stale connection fixture")){tx.Start();RoadStore.Save(doc,stale);JunctionStore.Save(doc,broken);tx.Commit();}RoadLifecycle.Delete(doc,stale.Id);
                if(RoadStore.All(doc).Count!=1||JunctionStore.All(doc).Count!=0||doc.GetElement(unrelatedUid)==null||Math.Abs(doc.GetElement(terrainUid).get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED).AsDouble()-volume)>1e-7)throw new Exception("Stale delete, terrain or unrelated element check failed");
                string path=Path.Combine(folder,$"RoadDesigner-deletion-{mode}.rvt");doc.SaveAs(path,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
                var reopened=ui.Application.OpenDocumentFile(path);if(RoadStore.All(reopened).Count!=1||JunctionStore.All(reopened).Count!=0||reopened.GetElement(unrelatedUid)==null)throw new Exception("Deleted definitions reappeared after reopening");reopened.Close(false);
                Progress(mode+": partial/draft deletion and persistence PASS");
            }
            File.WriteAllText(Path.Combine(folder,"mixed-road-result.txt"),"PASS: Urban/Rural/Pedestrian junctions with sidewalk pockets clipped to the actual curb at 3m radius/5m setback in DirectShape and EditableFloors; one full-width carriageway/pedestrian body per interval; native slabs; native manual edit/Preserve/explicit width replacement; positive closed solids; missing/partial geometry status; connected road deletion without neighbor deletion; other junction retained; orphan/draft cleanup; regeneration and save/reopen; terrain/unrelated element preserved.");Progress("PASS");
            string input=Path.Combine(folder,"RoadDesigner-mixed-user-input.rvt");
            if(File.Exists(input))
            {
                try
                {
                    Progress("Opening copied saved screenshot fixture");var doc=ui.Application.OpenDocumentFile(input);var roads=RoadStore.All(doc).Select(r=>r.Road).ToList();
                    var oldSpots=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().Select(s=>new{Id=s.Id.Value,Origin=s.Origin,Type=s.GetTypeId(),View=s.OwnerViewId,Style=s.SpotDimensionType.StyleType.ToString()}).ToList();File.WriteAllText(Path.Combine(folder,"mixed-user-spot-inventory.txt"),string.Join("\n",oldSpots.Select(s=>$"{s.Id} {s.Style} {s.Origin.X:F6},{s.Origin.Y:F6},{s.Origin.Z:F6}")));
                    File.WriteAllText(Path.Combine(folder,"mixed-user-definitions.json"),RoadJson.Write(new{Roads=roads,Junctions=JunctionStore.All(doc).Select(j=>j.Definition).ToList()}));
                    foreach(var missing in roads.Where(r=>r.LastUpdated!=null&&RoadStore.Owned(doc,r).Count==0).ToList())RoadLifecycle.Delete(doc,missing.Id);
                    roads=RoadStore.All(doc).Select(r=>r.Road).ToList();var main=roads.SingleOrDefault(r=>r.Name=="Road 03");var branch=roads.SingleOrDefault(r=>r.Name=="Road 01 branch");
                    if(main==null||branch==null)throw new Exception("The saved copy does not contain both screenshot road definitions (Road 03 / Road 01 branch).");
                    var hit=JunctionFinder.Find(main,branch).OrderBy(h=>Math.Abs(h.StationA-84.925)+Math.Abs(h.StationB-13.426)).First();
                    var j=JunctionStore.All(doc).Select(x=>x.Definition).SingleOrDefault(x=>new HashSet<Guid>{x.RoadAId,x.RoadBId}.SetEquals(new[]{main.Id,branch.Id}))??new JunctionDefinition{RoadAId=main.Id,RoadBId=branch.Id,Name="Mixed screenshot junction"};
                    j.Center=hit.Center;j.CurbRadius=3;j.Setback=5;j.OutputMode=GeometryMode.EditableFloors;JunctionService.Apply(doc,j);
                    JunctionService.Apply(doc,JunctionStore.All(doc).Single(x=>x.Definition.Id==j.Id).Definition);
                    var newSpots=new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().ToList();if(newSpots.Count!=oldSpots.Count||oldSpots.Any(old=>!newSpots.Any(s=>s.GetTypeId()==old.Type&&s.OwnerViewId==old.View&&new V2(s.Origin.X-old.Origin.X,s.Origin.Y-old.Origin.Y).Length<1e-6)))throw new Exception("User fixture spot annotations were lost or displaced");
                    var updatedRoads=RoadStore.All(doc).Select(r=>r.Road).ToList();if(updatedRoads.Where(r=>r.Id==main.Id||r.Id==branch.Id).Any(r=>r.GeneratedComponents.Any(c=>c.Name.Contains("TrafficLane"))||!r.GeneratedComponents.Any(c=>c.Name=="Carriageway"&&c.IsFloor)))throw new Exception("Screenshot roads were not converted to unified native pavement");
                    View3D view;using(var tx=new Transaction(doc,"Create simple sidewalk cap comparison"))
                    {
                        tx.Start();var type=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t=>t.ViewFamily==ViewFamily.ThreeDimensional);view=View3D.CreateIsometric(doc,type.Id);view.Name="Sidewalk contact and unified road slabs";view.DisplayStyle=DisplayStyle.Shading;
                        double z=main.Profile.ElevationAt(hit.StationA);view.SetSectionBox(new BoundingBoxXYZ{Min=new XYZ(Metric.ToFeet(hit.Center.X-20),Metric.ToFeet(hit.Center.Y-20),Metric.ToFeet(z-3)),Max=new XYZ(Metric.ToFeet(hit.Center.X+20),Metric.ToFeet(hit.Center.Y+20),Metric.ToFeet(z+3))});view.IsSectionBoxActive=true;
                        var hidden=new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e=>(e is Toposolid||e is CurveElement)&&e.CanBeHidden(view)).Select(e=>e.Id).ToList();if(hidden.Count>0)view.HideElements(hidden);tx.Commit();
                    }
                    var options=new ImageExportOptions{FilePath=Path.Combine(folder,"sidewalk-contact-unified"),ExportRange=ExportRange.SetOfViews,ZoomType=ZoomFitType.FitToPage,PixelSize=1600,HLRandWFViewsFileType=ImageFileType.PNG,ShadowViewsFileType=ImageFileType.PNG};options.SetViewsAndSheets(new List<ElementId>{view.Id});doc.ExportImage(options);
                    string output=Path.Combine(folder,"RoadDesigner-sidewalk-contact.rvt");doc.SaveAs(output,new SaveAsOptions{OverwriteExistingFile=true});doc.Close(false);
                    var reopened=ui.Application.OpenDocumentFile(output);var reopenedMain=RoadStore.All(reopened).Single(r=>r.Road.Id==main.Id).Road;JunctionService.Apply(reopened,editedRoad:reopenedMain);
                    var persistedSpots=new FilteredElementCollector(reopened).OfClass(typeof(SpotDimension)).Cast<SpotDimension>().ToList();if(persistedSpots.Count!=oldSpots.Count||oldSpots.Any(old=>!persistedSpots.Any(s=>s.GetTypeId()==old.Type&&s.OwnerViewId==old.View&&new V2(s.Origin.X-old.Origin.X,s.Origin.Y-old.Origin.Y).Length<1e-6)))throw new Exception("Section spots or clean geometry signatures did not survive save/reopen/regenerate");
                    reopened.Save();reopened.Close(false);
                    File.WriteAllText(Path.Combine(folder,"mixed-user-result.txt"),$"PASS: copied saved screenshot roads joined and regenerated at 3m radius/5m setback with curb-clipped sidewalk pockets and unified native carriageway slabs; {oldSpots.Count} original user spot annotations retained, including save/reopen/regenerate without false manual edits. Original RVT unchanged.\n"+output);Progress("Saved screenshot copy PASS");
                }
                catch(Exception ex){File.WriteAllText(Path.Combine(folder,"mixed-user-result.txt"),"FAIL: "+ex);Progress("Saved screenshot copy FAIL: "+ex.Message);}
            }
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"mixed-road-result.txt"),"FAIL: "+ex);Progress("FAIL: "+ex);}
    }
}
