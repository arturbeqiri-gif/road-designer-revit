using RoadDesigner.Core.Corridor;
namespace RoadDesigner.Core.Geometry;

public static class PlanOutline
{
    // Boundary of the top surface only: internal diagonals and sampling cross-edges cancel.
    public static List<(V2 Start,V2 End)> FromMesh(ComponentMesh mesh)
    {
        bool Top(int i)=>mesh.PatchTopVertexCount>0?i<mesh.PatchTopVertexCount:i%4<=1;
        var edges=new Dictionary<(int,int),int>();
        foreach(var face in mesh.Faces.Where(f=>Top(f.A)&&Top(f.B)&&Top(f.C)))
            foreach(var (a,b) in new[]{(face.A,face.B),(face.B,face.C),(face.C,face.A)})
            {var key=(Math.Min(a,b),Math.Max(a,b));edges[key]=edges.GetValueOrDefault(key)+1;}
        return edges.Where(e=>e.Value==1).Select(e=>(mesh.Vertices[e.Key.Item1].XY,mesh.Vertices[e.Key.Item2].XY)).Where(e=>(e.Item2-e.Item1).Length>1e-6).ToList();
    }
}
