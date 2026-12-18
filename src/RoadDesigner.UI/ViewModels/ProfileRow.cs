using RoadDesigner.Core.Models;
using RoadDesigner.Core.VerticalProfile;
using System.ComponentModel;
namespace RoadDesigner.UI.ViewModels;
public sealed class ProfileRow(RoadDefinition road,ProfilePoint point):INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Notify()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    public ProfilePoint Point { get; }=point;
    public double Station { get=>Point.Station; set=>Point.Station=value; }
    public double Elevation { get=>Point.Elevation; set=>Point.Elevation=value; }
    public double CurveLength { get=>Point.CurveLength; set=>Point.CurveLength=value; }
    public double? ExistingElevation => GroundAt(road,Station);
    public double Gradient
    {
        get{int i=road.Profile.Points.IndexOf(Point);return i>=0&&i<road.Profile.Points.Count-1?road.Profile.Grade(i)*100:0;}
        set{int i=road.Profile.Points.IndexOf(Point);if(i>=0&&i<road.Profile.Points.Count-1){var next=road.Profile.Points[i+1];next.Elevation=Point.Elevation+value/100*(next.Station-Station);}}
    }
    public static double? GroundAt(RoadDefinition road,double s)
    {
        if(road.Ground.Count==0||s<road.Ground[0].Station-1e-7||s>road.Ground[^1].Station+1e-7)return null;
        int i=road.Ground.FindLastIndex(p=>p.Station<=s);i=Math.Clamp(i,0,road.Ground.Count-1);
        var a=road.Ground[i];if(Math.Abs(a.Station-s)<1e-7)return a.IsAvailable?a.Elevation:null;
        if(i==road.Ground.Count-1)return a.IsAvailable?a.Elevation:null;
        var b=road.Ground[i+1];return a.IsAvailable&&b.IsAvailable?a.Elevation+(b.Elevation-a.Elevation)*(s-a.Station)/(b.Station-a.Station):null;
    }
}
