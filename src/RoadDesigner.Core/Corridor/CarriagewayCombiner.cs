using System.Security.Cryptography;
using System.Text;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Core.Corridor;

public static class CarriagewayCombiner
{
    public static List<ComponentMesh> Combine(RoadDefinition road,List<ComponentMesh> meshes)
    {
        var left=road.Section.Left.FirstOrDefault();var right=road.Section.Right.FirstOrDefault();
        if(left==null||right==null||left.Type is not (ComponentType.TrafficLane or ComponentType.Sidewalk)||right.Type!=left.Type||left.Material!=right.Material||Math.Abs(left.Thickness-right.Thickness)>1e-8||Math.Abs(left.ElevationOffset-right.ElevationOffset)>1e-8||road.PreservedComponentIds.Contains(left.Id)||road.PreservedComponentIds.Contains(right.Id))return meshes;
        var result=new List<ComponentMesh>();var consumed=new HashSet<ComponentMesh>();
        foreach(var mesh in meshes)
        {
            if(consumed.Contains(mesh))continue;
            if(mesh.ComponentId!=left.Id){result.Add(mesh);continue;}
            var other=meshes.SingleOrDefault(m=>m.ComponentId==right.Id&&Math.Abs(m.Start-mesh.Start)<1e-8&&Math.Abs(m.End-mesh.End)<1e-8);
            if(other==null||other.Vertices.Count!=mesh.Vertices.Count){result.Add(mesh);continue;}
            int rows=mesh.Vertices.Count/4;
            if(Enumerable.Range(0,rows).Any(i=>(mesh.Vertices[i*4]-other.Vertices[i*4]).Length>1e-8||(mesh.Vertices[i*4+3]-other.Vertices[i*4+3]).Length>1e-8)){result.Add(mesh);continue;}
            var joined=new ComponentMesh{ComponentId=Id(road.Id,left.Id,right.Id),SourceComponentIds=[left.Id,right.Id],Type=left.Type,Component=left.Type==ComponentType.TrafficLane?"Carriageway":"Pedestrian pavement",Thickness=mesh.Thickness,Material=mesh.Material,Start=mesh.Start,End=mesh.End,SurfaceArea=mesh.SurfaceArea+other.SurfaceArea,PatchTopVertexCount=rows*3};
            joined.RowStations.AddRange(mesh.RowStations);
            for(int i=0;i<rows;i++)joined.Vertices.AddRange([other.Vertices[i*4+1],mesh.Vertices[i*4],mesh.Vertices[i*4+1]]);
            int top=joined.PatchTopVertexCount;joined.Vertices.AddRange(joined.Vertices.ToArray().Select(p=>p-new Geometry.V3(0,0,joined.Thickness)));
            int Map(int i,bool isLeft)=>(i%4) switch{0=>i/4*3+1,1=>i/4*3+(isLeft?2:0),2=>top+i/4*3+(isLeft?2:0),_=>top+i/4*3+1};
            var faces=mesh.Faces.Select(f=>(A:Map(f.A,true),B:Map(f.B,true),C:Map(f.C,true))).Concat(other.Faces.Select(f=>(A:Map(f.A,false),B:Map(f.B,false),C:Map(f.C,false))));
            // Only the shared centerline side faces cancel. Every design top/bottom
            // triangle is retained, including its original non-planar diagonal.
            var grouped=faces.GroupBy(f=>{int[] k=[f.A,f.B,f.C];Array.Sort(k);return(k[0],k[1],k[2]);}).ToList();
            if(grouped.Any(g=>g.Count()>2))throw new ArgumentException("Invalid coincident carriageway faces.");
            joined.Faces.AddRange(grouped.Where(g=>g.Count()==1).Select(g=>g.Single()));
            joined.PatchBoundary.AddRange(Enumerable.Range(0,rows).Select(i=>i*3));joined.PatchBoundary.Add((rows-1)*3+1);joined.PatchBoundary.AddRange(Enumerable.Range(0,rows).Reverse().Select(i=>i*3+2));joined.PatchBoundary.Add(1);
            joined.StartSectionIndices=[0,1,2,top,top+1,top+2];int last=(rows-1)*3;joined.EndSectionIndices=[last,last+1,last+2,top+last,top+last+1,top+last+2];
            if(Math.Abs(joined.Volume-mesh.Volume-other.Volume)>Math.Max(1e-7,joined.Volume*1e-8))throw new ArgumentException("Combining road halves changed their design volume.");
            result.Add(joined);consumed.Add(other);
        }
        return result;
    }
    public static Guid Id(Guid road,Guid left,Guid right)=>new(SHA256.HashData(Encoding.UTF8.GetBytes($"{road:N}/carriageway/{left:N}/{right:N}")).AsSpan(0,16));
}
