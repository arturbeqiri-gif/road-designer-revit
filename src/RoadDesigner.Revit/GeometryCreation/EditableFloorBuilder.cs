using System.Globalization;
using Autodesk.Revit.DB;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Revit.GeometryCreation;

public static class EditableFloorBuilder
{
    // Retry only the rejected longitudinal span. Each piece remains a native Floor
    // with the same component identity and the original design triangles.
    public static IEnumerable<(ComponentMesh Mesh,Floor Floor)> CreateSpans(
        Document doc,RoadDefinition road,ComponentMesh mesh,ElementId materialId)
    {
        string error="";
        foreach(bool explicitEdges in new[]{true,false})
        {
            Floor? result=null;
            using(var attempt=new SubTransaction(doc))
            {
                attempt.Start();
                try
                {
                    var candidate=Create(doc,road,mesh,materialId,explicitEdges);
                    if(attempt.Commit()==TransactionStatus.Committed)result=candidate;
                    else error="Revit rolled back the slab.";
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(Exception ex)
                {
                    if(attempt.GetStatus()==TransactionStatus.Started)attempt.RollBack();
                    error=ex.Message;
                }
            }
            if(result!=null){yield return (mesh,result);yield break;}
        }
        if(mesh.RowStations.Count<3||mesh.HasVariableThickness)
            throw new InvalidOperationException($"{mesh.Component} at {mesh.Start:F3} to {mesh.End:F3} m could not be built as a native Floor. {error}");
        int mid=mesh.RowStations.Count/2;
        foreach(var part in new[]{Slice(mesh,0,mid),Slice(mesh,mid,mesh.RowStations.Count-1)})
            foreach(var created in CreateSpans(doc,road,part,materialId))yield return created;
    }

    static ComponentMesh Slice(ComponentMesh source,int first,int last)
    {
        if(source.ParkingRowStarts.Count>0)return SliceParking(source,first,last);
        bool patch=source.PatchTopVertexCount>0;
        int columns=patch?source.PatchTopVertexCount/source.RowStations.Count:2;
        int stride=patch?columns:4;
        var part=new ComponentMesh{Start=source.RowStations[first],End=source.RowStations[last],
            ComponentId=source.ComponentId,SourceComponentIds=source.SourceComponentIds,Component=source.Component,
            Type=source.Type,Thickness=source.Thickness,Material=source.Material,RequiresFloor=source.RequiresFloor};
        part.RowStations.AddRange(source.RowStations.GetRange(first,last-first+1));
        for(int row=first;row<=last;row++)
            for(int col=0;col<columns;col++)part.Vertices.Add(source.Vertices[row*stride+col]);
        int n=part.PatchTopVertexCount=part.Vertices.Count;
        int Map(int i)=>i/stride*columns+i%stride-first*columns;
        bool InRange(int i)=>i>=first*stride&&i<(last+1)*stride&&i%stride<columns;
        foreach(var (a,b,c) in source.Faces)
        {
            if(!InRange(a)||!InRange(b)||!InRange(c))continue;
            part.Faces.Add((Map(a),Map(b),Map(c)));
            part.SurfaceArea+=(source.Vertices[b]-source.Vertices[a]).Cross(source.Vertices[c]-source.Vertices[a]).Length/2;
        }
        for(int i=0;i<n;i+=columns)part.PatchBoundary.Add(i);
        for(int i=n-columns+1;i<n;i++)part.PatchBoundary.Add(i);
        for(int i=n-columns-1;i>=0;i-=columns)part.PatchBoundary.Add(i);
        for(int i=columns-2;i>0;i--)part.PatchBoundary.Add(i);
        return part;
    }

    static ComponentMesh SliceParking(ComponentMesh source,int first,int last)
    {
        int from=source.ParkingRowStarts[first];
        int after=last+1==source.ParkingRowStarts.Count?source.PatchTopVertexCount:source.ParkingRowStarts[last+1];
        var part=new ComponentMesh{Component=source.Component,ComponentId=source.ComponentId,SourceComponentIds=source.SourceComponentIds,
            Material=source.Material,Thickness=source.Thickness,Type=source.Type,PatchTopVertexCount=after-from,
            Start=source.RowStations[first],End=source.RowStations[last]};
        part.Vertices.AddRange(source.Vertices.GetRange(from,after-from));
        part.RowStations.AddRange(source.RowStations.GetRange(first,last-first+1));
        for(int row=first;row<=last;row++)part.ParkingRowStarts.Add(source.ParkingRowStarts[row]-from);
        foreach(var (a,b,c) in source.Faces)
        {
            if(a<from||a>=after||b<from||b>=after||c<from||c>=after)continue;
            part.Faces.Add((a-from,b-from,c-from));
            part.SurfaceArea+=(source.Vertices[b]-source.Vertices[a]).Cross(source.Vertices[c]-source.Vertices[a]).Length/2;
        }
        part.PatchBoundary=part.ParkingRowStarts.Concat(part.ParkingRowStarts.Skip(1).Append(after-from)
            .Select(i=>i-1).Reverse()).Distinct().ToList();
        return part;
    }

    public static Floor Create(Document doc,RoadDefinition road,ComponentMesh mesh,ElementId materialId,bool explicitEdges=true)
    {
        if(mesh.HasVariableThickness)throw new InvalidOperationException("This transition has varying thickness; a DirectShape is required to preserve its underside.");
        bool patch=mesh.PatchTopVertexCount>0;int count=mesh.Vertices.Count/4;
        var top=patch?mesh.Vertices.Take(mesh.PatchTopVertexCount).ToArray():Enumerable.Range(0,count).SelectMany(i=>new[]{mesh.Vertices[i*4],mesh.Vertices[i*4+1]}).ToArray();
        double baseline=Metric.ToFeet(top[0].Z),thickness=Metric.ToFeet(mesh.Thickness);
        var level=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>Math.Abs(l.Elevation-baseline)).FirstOrDefault()??throw new InvalidOperationException("Create a level before generating editable floors.");
        string key="RRD "+mesh.Thickness.ToString("F4",CultureInfo.InvariantCulture)+"m "+materialId.Value;
        var types=new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().ToList();
        bool Matches(FloorType type){var layers=type.GetCompoundStructure()?.GetLayers();return layers?.Count==1&&Math.Abs(layers[0].Width-thickness)<1e-7&&layers[0].MaterialId==materialId;}
        var type=types.FirstOrDefault(t=>t.Name.StartsWith(key,StringComparison.Ordinal)&&Matches(t));
        if(type==null)
        {
            var template=types.FirstOrDefault(t=>!t.IsFoundationSlab)??throw new InvalidOperationException("No usable Floor Type exists in this project.");
            string name=key;for(int n=2;types.Any(t=>t.Name==name);n++)name=key+" #"+n;
            type=(FloorType)template.Duplicate(name);var structure=template.GetCompoundStructure()??throw new InvalidOperationException("Floor template has no compound structure.");
            structure.SetLayers(new List<CompoundStructureLayer>{new(thickness,MaterialFunctionAssignment.Structure,materialId)});type.SetCompoundStructure(structure);
        }
        XYZ XY(V3 p)=>new(Metric.ToFeet(p.X+road.Origin.X),Metric.ToFeet(p.Y+road.Origin.Y),0);
        var boundary=patch?mesh.PatchBoundary.Select(i=>XY(mesh.Vertices[i])).ToArray():Enumerable.Range(0,count).Select(i=>XY(mesh.Vertices[i*4])).Concat(Enumerable.Range(0,count).Reverse().Select(i=>XY(mesh.Vertices[i*4+1]))).ToArray();
        var loop=new CurveLoop();for(int i=0;i<boundary.Length;i++)loop.Append(Line.CreateBound(boundary[i],boundary[(i+1)%boundary.Length]));
        var floor=Floor.Create(doc,new List<CurveLoop>{loop},type.Id,level.Id);floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(baseline-level.Elevation);doc.Regenerate();
        using var editor=floor.GetSlabShapeEditor();editor.Enable();doc.Regenerate();var vertices=editor.SlabShapeVertices.Cast<SlabShapeVertex>().ToList();var selected=new List<SlabShapeVertex>();
        foreach(var point in top)
        {
            var p=XY(point);var vertex=vertices.FirstOrDefault(v=>Math.Abs(v.Position.X-p.X)<1e-5&&Math.Abs(v.Position.Y-p.Y)<1e-5);
            if(vertex==null){vertex=editor.AddPoint(new XYZ(p.X,p.Y,baseline));vertices.Add(vertex);}editor.ModifySubElement(vertex,Metric.ToFeet(point.Z)-baseline);selected.Add(vertex);
        }
        doc.Regenerate();
        if(explicitEdges&&patch)
        {
            var edges=new Dictionary<(int,int),int>();foreach(var face in mesh.Faces.Where(f=>f.A<mesh.PatchTopVertexCount&&f.B<mesh.PatchTopVertexCount&&f.C<mesh.PatchTopVertexCount))foreach(var edge in new[]{(face.A,face.B),(face.B,face.C),(face.C,face.A)}){var keyEdge=(Math.Min(edge.Item1,edge.Item2),Math.Max(edge.Item1,edge.Item2));edges[keyEdge]=edges.GetValueOrDefault(keyEdge)+1;}
            foreach(var edge in edges.Where(e=>e.Value==2))editor.AddSplitLine(selected[edge.Key.Item1],selected[edge.Key.Item2]);
        }
        else if(explicitEdges){for(int i=1;i<count-1;i++)editor.AddSplitLine(selected[i*2],selected[i*2+1]);for(int i=0;i<count-1;i++)editor.AddSplitLine(selected[i*2],selected[(i+1)*2+1]);}
        doc.Regenerate();var faces=HostObjectUtils.GetTopFaces(floor).Select(r=>floor.GetGeometryObjectFromReference(r)).OfType<Face>().ToList();
        foreach(var face in mesh.Faces)
        {
            if(patch?(face.A>=mesh.PatchTopVertexCount||face.B>=mesh.PatchTopVertexCount||face.C>=mesh.PatchTopVertexCount):(face.A%4>1||face.B%4>1||face.C%4>1))continue;
            var p=(mesh.Vertices[face.A]+mesh.Vertices[face.B]+mesh.Vertices[face.C])*(1d/3);var xy=XY(p);var ray=Line.CreateBound(new XYZ(xy.X,xy.Y,Metric.ToFeet(p.Z)-100),new XYZ(xy.X,xy.Y,Metric.ToFeet(p.Z)+100));bool matches=false;
            foreach(var surface in faces)if(surface.Intersect(ray,out IntersectionResultArray hits)==SetComparisonResult.Overlap&&hits!=null)foreach(IntersectionResult hit in hits)if(Math.Abs(hit.XYZPoint.Z-Metric.ToFeet(p.Z))<=Metric.ToFeet(0.003))matches=true;
            if(!matches)throw new InvalidOperationException("Native floor top differs from the road design by more than 3 mm.");
        }
        return floor;
    }
}
