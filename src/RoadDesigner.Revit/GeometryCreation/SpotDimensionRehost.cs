using Autodesk.Revit.DB;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.Persistence;
namespace RoadDesigner.Revit.GeometryCreation;

// Short-lived, transaction-group-scoped snapshots. Restored dimensions remain
// user annotations; they are never registered as generated road auxiliaries.
public sealed class SpotDimensionRehost
{
    sealed record Value(long Id,StorageType Storage,object? Data);
    sealed record Snapshot(string UniqueId,ElementId Id,ElementId ViewId,ElementId TypeId,DimensionStyleType Style,Guid? RoadId,Guid? ComponentId,XYZ Point,XYZ Bend,XYZ End,XYZ? Text,bool Leader,bool Shoulder,bool Pinned,bool LinearReference,bool Upward,List<Value> Values);
    readonly List<Snapshot> snapshots=[];
    public HashSet<ElementId> AllowedIds=>snapshots.Select(s=>s.Id).ToHashSet();
    public static SpotDimensionRehost Capture(Document doc,IEnumerable<ElementId> replacementIds)
    {
        var ids=replacementIds.ToHashSet();var session=new SpotDimensionRehost();if(ids.Count==0)return session;
        foreach(var spot in new FilteredElementCollector(doc).OfClass(typeof(SpotDimension)).Cast<SpotDimension>())
        {
            var reference=spot.References.Cast<Reference>().FirstOrDefault(r=>ids.Contains(r.ElementId));if(reference==null)continue;
            var style=spot.SpotDimensionType.StyleType;if(style is not (DimensionStyleType.SpotElevation or DimensionStyleType.SpotCoordinate))continue;
            var host=doc.GetElement(reference.ElementId);var point=spot.Origin;
            // Origin is the measured location for a spot. Use the old referenced
            // top face to recover its actual elevation without moving its XY.
            if(host.GetGeometryObjectFromReference(reference) is Face face)
            {
                var ray=Line.CreateBound(new XYZ(point.X,point.Y,point.Z-10000),new XYZ(point.X,point.Y,point.Z+10000));
                if(face.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null&&hits.Size>0)point=hits.Cast<IntersectionResult>().OrderBy(h=>Math.Abs(h.XYZPoint.Z-point.Z)).First().XYZPoint;
            }
            else if(host.GetGeometryObjectFromReference(reference) is Edge edge&&edge.AsCurve().Project(point) is { } projected)point=projected.XYZPoint;
            bool upward=true;double closest=double.PositiveInfinity;
            using(var options=new Options())foreach(var solid in host.get_Geometry(options).OfType<Solid>())foreach(Face f in solid.Faces)
            {
                var box=f.GetBoundingBox();double normal=f.ComputeNormal((box.Min+box.Max)*0.5).Z;if(Math.Abs(normal)<0.1)continue;
                var ray=Line.CreateBound(new XYZ(point.X,point.Y,point.Z-10000),new XYZ(point.X,point.Y,point.Z+10000));
                if(f.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null)foreach(IntersectionResult h in hits)if(Math.Abs(h.XYZPoint.Z-point.Z)<closest){closest=Math.Abs(h.XYZPoint.Z-point.Z);upward=normal>0;}
            }
            var view=(View)doc.GetElement(spot.OwnerViewId);bool leader=spot.HasLeader,shoulder=leader&&spot.LeaderHasShoulder;var end=leader?spot.LeaderEndPosition:point+view.RightDirection*2;var bend=shoulder?spot.LeaderShoulderPosition:point+view.RightDirection;
            Guid? component=null;var entity=host.GetEntity(ComponentOwnership.Schema);if(entity.IsValid()){using var json=System.Text.Json.JsonDocument.Parse(entity.Get<string>("Json"));if(json.RootElement.TryGetProperty("ComponentId",out var value)&&value.TryGetGuid(out var guid))component=guid;}
            var values=new List<Value>();
            foreach(Parameter p in spot.Parameters)
            {
                if(p.IsReadOnly||!p.HasValue||p.StorageType==StorageType.None)continue;
                object? data=p.StorageType switch{StorageType.String=>p.AsString(),StorageType.Double=>p.AsDouble(),StorageType.Integer=>p.AsInteger(),StorageType.ElementId=>p.AsElementId(),_=>null};
                if(data is ElementId id&&ids.Contains(id))continue;values.Add(new(p.Id.Value,p.StorageType,data));
            }
            session.snapshots.Add(new(spot.UniqueId,spot.Id,spot.OwnerViewId,spot.GetTypeId(),style,ComponentOwnership.RoadId(host),component,point,bend,end,spot.IsTextPositionAdjustable()?spot.TextPosition:null,leader,shoulder,spot.Pinned,reference.ElementReferenceType==ElementReferenceType.REFERENCE_TYPE_LINEAR,upward,values));
        }
        return session;
    }
    public int Restore(Document doc,IEnumerable<RoadDefinition> owners)
    {
        var missing=snapshots.Where(s=>doc.GetElement(s.UniqueId)==null).ToList();if(missing.Count==0)return 0;
        var definitions=owners.ToList();var records=definitions.SelectMany(r=>r.GeneratedComponents.Select(c=>(Road:r.Id,Component:c))).ToDictionary(p=>p.Component.UniqueId);
        var elements=definitions.SelectMany(r=>RoadStore.Owned(doc,r)).Distinct().Select(doc.GetElement).ToList();
        using var tx=new Transaction(doc,"Reattach road spot elevations and coordinates");tx.Start();
        var restoredPoints=new List<(ElementId Id,XYZ Point)>();var reshaped=new HashSet<ElementId>();
        foreach(var saved in missing)
        {
            var view=(View)doc.GetElement(saved.ViewId);
            var matches=new List<(Element Element,Reference Reference,XYZ Point,int Priority,double Delta)>();
            foreach(var element in elements)
            {
                using var options=new Options{ComputeReferences=true,DetailLevel=ViewDetailLevel.Fine};var geometry=element.get_Geometry(options);if(geometry==null)continue;
                foreach(var solid in geometry.OfType<Solid>())foreach(Face face in solid.Faces)
                {
                    if(face.Reference==null)continue;var box=face.GetBoundingBox();if(face.ComputeNormal((box.Min+box.Max)*0.5).Z*(saved.Upward?1:-1)<0.1)continue;
                    var ray=Line.CreateBound(new XYZ(saved.Point.X,saved.Point.Y,saved.Point.Z-10000),new XYZ(saved.Point.X,saved.Point.Y,saved.Point.Z+10000));
                    if(face.Intersect(ray,out IntersectionResultArray hits)!=SetComparisonResult.Overlap||hits==null)continue;
                    int priority=2;if(records.TryGetValue(element.UniqueId,out var record)&&record.Road==saved.RoadId)priority=record.Component.ComponentId==saved.ComponentId||saved.ComponentId is { } id&&record.Component.SourceComponentIds.Contains(id)?0:1;
                    foreach(IntersectionResult hit in hits)matches.Add((element,face.Reference,hit.XYZPoint,priority,Math.Abs(hit.XYZPoint.Z-saved.Point.Z)));
                }
            }
            if(matches.Count==0)throw new InvalidOperationException($"Spot dimension {saved.Id.Value} is outside the updated road at its measured XY. Relocate/remove that annotation or keep the current road; the original model and annotations were restored.");
            bool restored=false;string? error=null;
            bool TryReference(Reference reference,XYZ point)
            {
                using var attempt=new SubTransaction(doc);attempt.Start();
                try
                {
                    var spot=Create(doc,saved,view,reference,point);
                    if(attempt.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit did not accept the annotation reference.");restoredPoints.Add((spot.Id,point));return true;
                }
                catch(Exception ex){if(attempt.GetStatus()==TransactionStatus.Started)attempt.RollBack();error=ex.Message;return false;}
            }
            var anchored=new HashSet<ElementId>();
            foreach(var match in matches.OrderBy(m=>m.Priority).ThenBy(m=>m.Delta))
            {
                // Sections may require the view-generated face/edge reference,
                // rather than the default model face at the same measured point.
                var references=new List<Reference>{match.Reference,new(match.Element)};
                using(var options=new Options{ComputeReferences=true,View=view})
                {
                    var geometry=match.Element.get_Geometry(options);
                    if(geometry!=null)foreach(var solid in geometry.OfType<Solid>())
                    {
                        foreach(Face face in solid.Faces){var projected=face.Project(match.Point);if(face.Reference!=null&&projected!=null&&face.IsInside(projected.UVPoint)&&projected.XYZPoint.DistanceTo(match.Point)<1e-5)references.Add(face.Reference);}
                        foreach(Edge edge in solid.Edges){var curve=edge.AsCurve();var projected=curve.Project(match.Point);if(edge.Reference!=null&&projected!=null&&curve.IsInside(projected.Parameter)&&projected.XYZPoint.DistanceTo(match.Point)<1e-5)references.Add(edge.Reference);}
                    }
                }
                foreach(var reference in references.DistinctBy(r=>r.ConvertToStableRepresentation(doc)))
                {
                    if(TryReference(reference,match.Point)){restored=true;break;}
                }
                if(!restored&&saved.LinearReference&&match.Element is Floor floor&&anchored.Add(floor.Id))
                {
                    using var anchor=new SubTransaction(doc);anchor.Start();
                    int restoreCount=restoredPoints.Count;
                    try
                    {
                        AddFloorAnchor(doc,floor,match.Point);
                        using var options=new Options{ComputeReferences=true,View=view};
                        foreach(var edge in floor.get_Geometry(options).OfType<Solid>().SelectMany(s=>s.Edges.Cast<Edge>()))
                        {
                            var curve=edge.AsCurve();var projected=curve.Project(match.Point);if(edge.Reference==null||projected==null||!curve.IsInside(projected.Parameter)||projected.XYZPoint.DistanceTo(match.Point)>1e-5)continue;
                            if(TryReference(edge.Reference,match.Point)){restored=true;break;}
                        }
                        if(restored){if(anchor.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Could not retain the section annotation anchor.");reshaped.Add(floor.Id);}else{anchor.RollBack();restoredPoints.RemoveRange(restoreCount,restoredPoints.Count-restoreCount);}
                    }
                    catch(Exception ex){if(anchor.GetStatus()==TransactionStatus.Started)anchor.RollBack();restoredPoints.RemoveRange(restoreCount,restoredPoints.Count-restoreCount);error=ex.Message;restored=false;}
                }
                if(restored)break;
            }
            if(!restored)throw new InvalidOperationException($"Could not reconnect spot dimension {saved.Id.Value} in view '{view.Name}': {error}. The update and annotations were rolled back.");
        }
        if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit rolled back spot annotation restoration.");
        foreach(var restored in restoredPoints){var spot=(SpotDimension)doc.GetElement(restored.Id);if(Math.Abs(spot.Origin.X-restored.Point.X)>1e-5||Math.Abs(spot.Origin.Y-restored.Point.Y)>1e-5)throw new InvalidOperationException("A restored spot would move its measured XY. The update was rolled back.");}
        foreach(var id in reshaped)if(doc.GetElement(id) is { } element&&records.TryGetValue(element.UniqueId,out var record)){record.Component.GeometrySignature=ComponentOwnership.Signature(element);record.Component.OwnedDependentUniqueIds=element.GetDependentElements(null).Select(doc.GetElement).Where(e=>e!=null&&!e.ViewSpecific&&e is not Dimension).Select(e=>e.UniqueId).ToList();}
        return missing.Count;
    }
    static SpotDimension Create(Document doc,Snapshot saved,View view,Reference reference,XYZ point)
    {
        var spot=saved.Style==DimensionStyleType.SpotElevation?doc.Create.NewSpotElevation(view,reference,point,saved.Bend,saved.End,point,saved.Leader):doc.Create.NewSpotCoordinate(view,reference,point,saved.Bend,saved.End,point,saved.Leader);
        if(spot==null)throw new InvalidOperationException("Could not recreate spot dimension "+saved.Id.Value);spot.SpotDimensionType=(SpotDimensionType)doc.GetElement(saved.TypeId);
        foreach(var value in saved.Values)
        {
            var p=spot.Parameters.Cast<Parameter>().FirstOrDefault(p=>p.Id.Value==value.Id);if(p==null||p.IsReadOnly)continue;
            if(value.Data is string text)p.Set(text);else if(value.Data is double number)p.Set(number);else if(value.Data is int integer)p.Set(integer);else if(value.Data is ElementId id&&id!=ElementId.InvalidElementId&&doc.GetElement(id)!=null)p.Set(id);
        }
        if(saved.Leader){spot.LeaderHasShoulder=saved.Shoulder;if(saved.Shoulder)spot.LeaderShoulderPosition=saved.Bend;spot.LeaderEndPosition=saved.End;}
        if(saved.Text!=null)spot.TextPosition=saved.Text;spot.Pinned=saved.Pinned;doc.Regenerate();return spot;
    }
    static void AddFloorAnchor(Document doc,Floor floor,XYZ measuredPoint)
    {
        var controls=new List<XYZ>();double before=Volume(floor);XYZ? topPoint=null;
        foreach(var r in HostObjectUtils.GetTopFaces(floor))
        {
            var face=(Face)floor.GetGeometryObjectFromReference(r);var mesh=face.Triangulate();for(int i=0;i<mesh.NumTriangles;i++){var t=mesh.get_Triangle(i);controls.Add((t.get_Vertex(0)+t.get_Vertex(1)+t.get_Vertex(2))/3);}
            var ray=Line.CreateBound(new XYZ(measuredPoint.X,measuredPoint.Y,measuredPoint.Z-10000),new XYZ(measuredPoint.X,measuredPoint.Y,measuredPoint.Z+10000));if(face.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null)foreach(IntersectionResult hit in hits)if(topPoint==null||hit.XYZPoint.Z>topPoint.Z)topPoint=hit.XYZPoint;
        }
        if(topPoint==null)throw new InvalidOperationException("No slab surface at the section annotation location.");
        double baseline=((Level)doc.GetElement(floor.LevelId)).Elevation+floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).AsDouble();
        using var editor=floor.GetSlabShapeEditor();if(!editor.IsEnabled)editor.Enable();var vertex=editor.SlabShapeVertices.Cast<SlabShapeVertex>().FirstOrDefault(v=>new XYZ(v.Position.X-topPoint.X,v.Position.Y-topPoint.Y,0).GetLength()<1e-6)??editor.AddPoint(topPoint);editor.ModifySubElement(vertex,topPoint.Z-baseline);doc.Regenerate();
        var faces=HostObjectUtils.GetTopFaces(floor).Select(r=>(Face)floor.GetGeometryObjectFromReference(r)).ToList();
        foreach(var point in controls)
        {
            var ray=Line.CreateBound(point-XYZ.BasisZ*100,point+XYZ.BasisZ*100);bool matches=false;
            foreach(var face in faces)if(face.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null)foreach(IntersectionResult hit in hits)if(Math.Abs(hit.XYZPoint.Z-point.Z)<0.003/0.3048)matches=true;
            if(!matches)throw new InvalidOperationException("The section annotation anchor would alter the designed slab surface.");
        }
        if(Math.Abs(Volume(floor)-before)>Math.Max(1e-6,before*1e-6))throw new InvalidOperationException("The section annotation anchor would alter the slab volume.");
        static double Volume(Element e)=>e.get_Geometry(new Options()).OfType<Solid>().Sum(s=>s.Volume);
    }
}
