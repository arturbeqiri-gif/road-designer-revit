using Autodesk.Revit.UI;
using RoadDesigner.Revit.Commands;
using System.Windows;
using System.Windows.Media;
namespace RoadDesigner.Revit;
public sealed class App:IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        const string tab="Plugins Turo";
        try{application.CreateRibbonTab(tab);}catch(Autodesk.Revit.Exceptions.ArgumentException){}
        var panel=application.CreateRibbonPanel(tab,"Road design");
        var command=typeof(ManagerCommand);
        var button=new PushButtonData(command.Name,"Road Designer",typeof(App).Assembly.Location,command.FullName){
            ToolTip="Open Road Manager to view, edit or create road segments.",
            LargeImage=RoadIcon(32),
            Image=RoadIcon(16)
        };
        panel.AddItem(button);
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication application)=>Result.Succeeded;
    static ImageSource RoadIcon(int size)
    {
        double scale=size/32d;
        var group=new DrawingGroup{Transform=new ScaleTransform(scale,scale)};
        using(var dc=group.Open())
        {
            var pen=new Pen(new SolidColorBrush(Color.FromRgb(37,99,155)),2.5);
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
            dc.DrawLine(pen,new(4,29),new(11,3));
            dc.DrawLine(pen,new(28,29),new(21,3));
            for(int y=5;y<30;y+=8)dc.DrawLine(pen,new(16,y),new(16,y+4));
        }
        var image=new DrawingImage(group);image.Freeze();return image;
    }
}
