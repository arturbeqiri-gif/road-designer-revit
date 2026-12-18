using System.Globalization;
using Autodesk.Revit.DB;
using RoadDesigner.Core.Corridor;
using RoadDesigner.Core.Geometry;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Revit.GeometryCreation;

public static class EditableFloorBuilder
{
    public static Floor Create(Document doc,RoadDefinition road,ComponentMesh mesh,ElementId materialId)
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
        if(patch)
        {
            var edges=new Dictionary<(int,int),int>();foreach(var face in mesh.Faces.Where(f=>f.A<mesh.PatchTopVertexCount&&f.B<mesh.PatchTopVertexCount&&f.C<mesh.PatchTopVertexCount))foreach(var edge in new[]{(face.A,face.B),(face.B,face.C),(face.C,face.A)}){var keyEdge=(Math.Min(edge.Item1,edge.Item2),Math.Max(edge.Item1,edge.Item2));edges[keyEdge]=edges.GetValueOrDefault(keyEdge)+1;}
            foreach(var edge in edges.Where(e=>e.Value==2))editor.AddSplitLine(selected[edge.Key.Item1],selected[edge.Key.Item2]);
        }
        else{for(int i=1;i<count-1;i++)editor.AddSplitLine(selected[i*2],selected[i*2+1]);for(int i=0;i<count-1;i++)editor.AddSplitLine(selected[i*2],selected[(i+1)*2+1]);}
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
