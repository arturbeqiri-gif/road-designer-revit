using RoadDesigner.Core.Models;
using RoadDesigner.Core.VerticalProfile;

namespace RoadDesigner.Core.Geometry;

// Surface coordinates are in project metres; alignment coordinates are relative to the road origin.
public static class ProfileGround
{
    public static List<GroundPoint> Along(TerrainSurface surface,RoadDefinition road)
        =>Sample(surface,0,road.Length,d=>road.Origin.XY+road.Alignment.At(d).Point,1);
    public static List<GroundPoint> Across(TerrainSurface surface,RoadDefinition road,double station)
        =>Sample(surface,-road.Section.Left.Sum(c=>c.Width)-1,road.Section.Right.Sum(c=>c.Width)+1,
            offset=>road.Origin.XY+road.Alignment.Offset(station,-offset),.20);
    static List<GroundPoint> Sample(TerrainSurface surface,double start,double end,Func<double,V2> point,double step)
    {
        int n=Math.Clamp((int)Math.Ceiling((end-start)/step),1,20000);
        var result=new List<GroundPoint>(n+1);
        for(int i=0;i<=n;i++){
            double d=start+(end-start)*i/n;
            bool found=surface.TryElevation(point(d),out double z);
            result.Add(new(){Station=d,Elevation=z,IsAvailable=found});
        }
        return result;
    }
}
