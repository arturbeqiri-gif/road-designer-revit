using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Models;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Revit.Persistence;
using RoadDesigner.Revit.Terrain;
using RoadDesigner.Revit.Transactions;
namespace RoadDesigner.Revit.GeometryCreation;

public enum ManualEditResolution { RequireChoice, Preserve, Overwrite }
public sealed class ManualEditConflict(List<GeneratedComponent> components):InvalidOperationException("Manual changes detected in: "+string.Join(", ",components.Select(c=>c.Name).Distinct()))
{
    public List<GeneratedComponent> Components { get; }=components;
}
public static class RoadGenerator
{
    public static void Generate(Document doc,RoadDefinition road,ManualEditResolution resolution=ManualEditResolution.RequireChoice,IReadOnlyList<ComponentMesh>? preparedMeshes=null,bool persistDefinition=true,HashSet<ElementId>? replacementScope=null,SpotDimensionRehost? annotationSession=null)
    {
        var work=RoadJson.Clone(road);bool migrating=RoadGeometryDeletion.PrepareDirectShapeMigration(doc,work);if(preparedMeshes==null)work.Validate();
        var modified=ComponentOwnership.Modified(doc,work);
        if(modified.Count>0&&resolution==ManualEditResolution.RequireChoice)throw new ManualEditConflict(modified);
        if(resolution==ManualEditResolution.Preserve)work.PreservedComponentIds=work.PreservedComponentIds.Concat(modified.Select(c=>c.ComponentId)).Distinct().ToList();
        foreach(bool left in work.ParkingZones.Select(z=>z.Left).Distinct())
        {
            var side=left?work.Section.Left:work.Section.Right;
            var roadside=side.SkipWhile(c=>c.Type is ComponentType.TrafficLane or ComponentType.Shoulder);
            if(roadside.Any(c=>work.PreservedComponentIds.Contains(c.Id)))
                throw new InvalidOperationException("Parking needs to move the roadside components. Clear the protection on the affected curb, gutter or sidewalk before applying.");
        }

        var meshes=(preparedMeshes??CorridorBuilder.Build(work)).Where(m=>!work.PreservedComponentIds.Contains(m.ComponentId)).ToList();
        var preserved=work.GeneratedComponents.Where(c=>work.PreservedComponentIds.Contains(c.ComponentId)&&doc.GetElement(c.UniqueId) is { } element&&ComponentOwnership.RoadId(element)==work.Id).ToList();
        var preserveIds=preserved.Select(r=>r.UniqueId).ToHashSet();
        var preservedSignatures=preserved.ToDictionary(r=>r.UniqueId,r=>ComponentOwnership.Signature(doc.GetElement(r.UniqueId)));
        var initialIds=new FilteredElementCollector(doc).WhereElementIsNotElementType().ToElementIds().ToHashSet();
        bool restoreAnnotations=annotationSession==null;annotationSession??=SpotDimensionRehost.Capture(doc,RoadStore.Owned(doc,work).Where(id=>!preserveIds.Contains(doc.GetElement(id).UniqueId)));
        using var group=new TransactionGroup(doc,"Apply road — "+work.Name);group.Start();
        try
        {
            using var tx=new Transaction(doc,"Replace unprotected road components");tx.Start();
            var failures=new RoadFailures(doc,work.Id,ElementId.InvalidElementId);
            tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true).SetFailuresPreprocessor(failures));
            var old=RoadStore.Owned(doc,work).Where(id=>!preserveIds.Contains(doc.GetElement(id).UniqueId)).ToList();
            // Delete inside the rollback-protected transaction before creating replacements.
            // This prevents old/new native Floor auto-join dependencies during migration.
            var allowed=RoadGeometryDeletion.KnownElements(doc,[work]);if(replacementScope!=null)allowed.UnionWith(replacementScope);
            allowed.UnionWith(annotationSession.AllowedIds);
            int internalDeleted=RoadGeometryDeletion.Delete(doc,old,allowed);
            doc.Regenerate();
            var records=new List<GeneratedComponent>(preserved);
            var outputNotes=new List<string>();
            var slopeChecks=new List<(ElementId Id,ComponentMesh Mesh)>();
            foreach(var p in work.Controls.Where(p=>!p.Driveway))
            {
                var side=p.Left?work.Section.Left:work.Section.Right;
                var lanes=side.Where(c=>c.Type==Site.SlopeSurface(side));
                if(lanes.Any(c=>work.PreservedComponentIds.Contains(c.Id)||preserved.Any(old=>old.SourceComponentIds.Contains(c.Id))))
                    throw new InvalidOperationException($"Station {p.Station:F2} m has protected pavement. Review manual edits in Alignment & output before changing this slope.");
            }
            foreach(var design in meshes)
            {
                var matId=MaterialId(doc,design);
                if(design.RequiresFloor||design.Type==ComponentType.Parking||
                    work.GeometryMode==GeometryMode.EditableFloors&&design.Type!=ComponentType.Marking)
                {
                    int count=0;
                    foreach(var (part,floor) in EditableFloorBuilder.CreateSpans(doc,work,design,matId))
                    {
                        Record(part,floor);count++;
                    }
                    if(count>1)outputNotes.Add($"{design.Component} at {design.Start:F2} m uses {count} editable Floor spans.");
                }
                else Record(design,CreateDirectShape(doc,work,design,matId));
            }
            void Record(ComponentMesh mesh,Element element)
            {
                doc.Regenerate();
                var solids=element.get_Geometry(new Options()).OfType<Solid>().Where(s=>s.Volume>0).ToArray();
                double volume=solids.Sum(s=>s.Volume)*Math.Pow(0.3048,3);
                if(volume<=0)throw new InvalidOperationException("No valid solid volume for "+mesh.Component);
                if(work.Controls.Any(p=>!p.Driveway && mesh.Type==Site.SlopeSurface(p.Left?work.Section.Left:work.Section.Right)))
                    slopeChecks.Add((element.Id,mesh));
                var entity=new Entity(ComponentOwnership.Schema);
                entity.Set("Json",RoadJson.Write(new{RoadId=work.Id,RoadName=work.Name,ComponentId=mesh.ComponentId,SourceComponentIds=mesh.SourceComponentIds,Component=mesh.Component,Material=mesh.Material,StationStart=work.StartingStation+mesh.Start,StationEnd=work.StartingStation+mesh.End,Length=mesh.End-mesh.Start,Area=mesh.SurfaceArea,Volume=volume,Units="m,m²,m³",VolumeBasis="Revit closed solid"}));element.SetEntity(entity);
                element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set($"Road {work.Id} | {mesh.Component} | {mesh.Material} | {mesh.Start:F3}–{mesh.End:F3} m | {volume:F3} m³");
                records.Add(new(){UniqueId=element.UniqueId,ComponentId=mesh.ComponentId,SourceComponentIds=mesh.SourceComponentIds.ToList(),Name=mesh.Component,IsFloor=element is Floor,MustRemainFloor=mesh.RequiresFloor||mesh.Type==ComponentType.Parking,GeometrySignature=ComponentOwnership.Signature(element),OwnedDependentUniqueIds=element.GetDependentElements(null).Select(id=>doc.GetElement(id)).Where(e=>e!=null).Select(e=>e.UniqueId).ToList()});
            }
            work.GeneratedComponents=records;work.GeneratedElementUniqueIds=records.Select(r=>r.UniqueId).ToList();work.LastUpdated=DateTimeOffset.Now;work.NeedsUpdate=false;if(persistDefinition)RoadStore.Save(doc,work);
            if(tx.Commit()!=TransactionStatus.Committed)
            {
                throw new InvalidOperationException("Revit rolled back road generation.");
            }
            if(preparedMeshes==null)VerifySlopes(doc,work,slopeChecks);
            foreach(var record in preserved)if(doc.GetElement(record.UniqueId) is not { } kept||ComponentOwnership.Signature(kept)!=preservedSignatures[record.UniqueId])throw new InvalidOperationException("Revit modified a protected component while updating its neighbors. The update was rolled back.");
            // Some native Floor helper elements are created only during commit, and are not
            // reported by GetDependentElements. Register only elements newly created by this operation.
            work.GeneratedAuxiliaryUniqueIds=work.GeneratedAuxiliaryUniqueIds.Where(uid=>doc.GetElement(uid)!=null).Concat(new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e=>!initialIds.Contains(e.Id)&&e is not Floor&&e is not DirectShape&&e is not DataStorage&&e is not Material&&e is not Level).Select(e=>e.UniqueId)).Distinct().ToList();
            work.GenerationNotes=[];
            work.GenerationNotes.AddRange(outputNotes);
            if(restoreAnnotations){int restored=annotationSession.Restore(doc,[work]);if(restored>0)work.GenerationNotes.Add($"{restored} user spot elevation/coordinate annotation(s) reattached to the updated road.");}
            if(migrating)work.GenerationNotes.Add("Legacy road Floors replaced by parametric DirectShape components.");if(internalDeleted>0)work.GenerationNotes.Add($"{internalDeleted} native Revit helper records removed with the old generated geometry.");
            if(persistDefinition){using var notes=new Transaction(doc,"Record road generation notes");notes.Start();RoadStore.Save(doc,work);if(notes.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not store road generation notes.");}
            if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit did not complete the road transaction group.");
            road.GeometryMode=work.GeometryMode;road.GeneratedComponents=work.GeneratedComponents;road.GeneratedElementUniqueIds=work.GeneratedElementUniqueIds;road.GeneratedAuxiliaryUniqueIds=work.GeneratedAuxiliaryUniqueIds;road.PreservedComponentIds=work.PreservedComponentIds;road.LastUpdated=work.LastUpdated;road.NeedsUpdate=false;road.Ground=work.Ground;road.GenerationNotes=work.GenerationNotes;
        }
        catch{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();throw;}
    }
    static void VerifySlopes(Document doc,RoadDefinition road,List<(ElementId Id,ComponentMesh Mesh)> generated)
    {
        foreach(var control in road.Controls.Where(c=>!c.Driveway))
        {
            double d=control.Station,offset=0;
            // Inside a trim the road surface belongs to the junction. The saved section is restored on deletion.
            if(road.JunctionCuts.Any(c=>(d>c.Start||c.Start==0)&&(d<c.End||c.End==road.Length)))continue;
            foreach(var c in control.Left?road.Section.Left:road.Section.Right)
            {
                if(c.Type==Site.SlopeSurface(control.Left?road.Section.Left:road.Section.Right))
                {
                    var faces=generated.Where(g=>g.Mesh.Start<=d+1e-6&&g.Mesh.End>=d-1e-6&&
                        (g.Mesh.ComponentId==c.Id||g.Mesh.SourceComponentIds.Contains(c.Id)))
                        .SelectMany(g=>doc.GetElement(g.Id).get_Geometry(new Options()).OfType<Solid>())
                        .SelectMany(solid=>solid.Faces.Cast<Face>()).ToList();
                    var (inner,outer)=Site.Heights(road,control.Left,c,d);
                    foreach(double t in new[]{.05,.95})
                    {
                        var xy=road.Alignment.Offset(d,(control.Left?1:-1)*(offset+c.Width*t))+road.Origin.XY;
                        double z=road.Profile.ElevationAt(d)+inner+(outer-inner)*t;
                        var point=new XYZ(Metric.ToFeet(xy.X),Metric.ToFeet(xy.Y),Metric.ToFeet(z));
                        if(!faces.Any(f=>f.Project(point) is {} hit&&hit.Distance<Metric.ToFeet(.0005)&&f.ComputeNormal(hit.UVPoint).Z>.5))
                            throw new InvalidOperationException($"Revit surface does not match the requested {control.Slope:F2}% slope at {d:F2} m. Changes rolled back. Check protected components and output mode.");
                    }
                }
                offset+=c.Width;
            }
        }
    }
    static ElementId MaterialId(Document doc,ComponentMesh mesh)
    {
        var material=new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m=>m.Name==mesh.Material);
        if(material!=null)return material.Id;
        var id=Material.Create(doc,mesh.Material);((Material)doc.GetElement(id)).Color=mesh.Type==ComponentType.Marking?new Color(250,250,250):mesh.Type==ComponentType.GreenStrip?new Color(95,153,85):mesh.Type==ComponentType.TrafficLane?new Color(65,68,72):new Color(175,180,185);return id;
    }
    static DirectShape CreateDirectShape(Document doc,RoadDefinition road,ComponentMesh mesh,ElementId materialId)
    {
        using var builder=new TessellatedShapeBuilder();builder.OpenConnectedFaceSet(true);
        XYZ P(int i){var p=mesh.Vertices[i];return new(Metric.ToFeet(p.X),Metric.ToFeet(p.Y),Metric.ToFeet(p.Z));}
        foreach(var f in mesh.Faces)builder.AddFace(new TessellatedFace(new List<XYZ>{P(f.A),P(f.B),P(f.C)},materialId));
        builder.CloseConnectedFaceSet();builder.Target=TessellatedShapeBuilderTarget.Solid;builder.Fallback=TessellatedShapeBuilderFallback.Abort;builder.Build();
        var shapes=builder.GetBuildResult().GetGeometricalObjects();
        if(shapes.Count==0||shapes.Any(s=>s is not Solid solid||solid.Volume<=0))throw new InvalidOperationException("Revit could not create a closed solid for "+mesh.Component);
        var transform=Transform.CreateTranslation(new XYZ(Metric.ToFeet(road.Origin.X),Metric.ToFeet(road.Origin.Y),0));
        var geometry=shapes.Cast<Solid>().Select(s=>(GeometryObject)SolidUtils.CreateTransformed(s,transform)).ToList();
        var element=Autodesk.Revit.DB.DirectShape.CreateElement(doc,new ElementId(BuiltInCategory.OST_GenericModel));element.ApplicationId=RoadStore.ApplicationId;element.ApplicationDataId=road.Id.ToString();element.Name=$"{road.Name} — {mesh.Component} {Metric.Station(road.StartingStation+mesh.Start)}";element.SetShape(geometry);RoadPlanGraphics.SetOutline(element,road,mesh);return element;
    }
}
