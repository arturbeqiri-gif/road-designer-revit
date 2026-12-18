using Autodesk.Revit.UI;
using RoadDesigner.Revit.Commands;
namespace RoadDesigner.Revit;
public sealed class App:IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        const string tab="Road Designer";
        try{application.CreateRibbonTab(tab);}catch(Autodesk.Revit.Exceptions.ArgumentException){}
        var panel=application.CreateRibbonPanel(tab,"Road design");
        foreach(var (text,type) in new[]{("Create Road",typeof(CreateRoadCommand)),("Edit Profile",typeof(EditProfileCommand)),("Edit Section",typeof(EditSectionCommand)),("Generate / Update",typeof(GenerateCommand)),("Road Manager",typeof(ManagerCommand))})
        {var data=new PushButtonData(type.Name,text,typeof(App).Assembly.Location,type.FullName){ToolTip=text+" — metric, parametric road design",LargeImage=Icon(text),Image=Icon(text)};panel.AddItem(data);}
        return Result.Succeeded;
    }
    public Result OnShutdown(UIControlledApplication application)=>Result.Succeeded;
    static System.Windows.Media.ImageSource Icon(string command)
    {
        var group=new System.Windows.Media.DrawingGroup();
        using(var dc=group.Open())
        {
            var blue=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37,99,155));
            var pen=new System.Windows.Media.Pen(blue,2.5);
            dc.DrawRectangle(System.Windows.Media.Brushes.Transparent,null,new System.Windows.Rect(0,0,32,32));
            if(command=="Edit Profile")
            {dc.DrawLine(pen,new(3,27),new(3,4));dc.DrawLine(pen,new(3,27),new(29,27));dc.DrawLine(pen,new(4,22),new(14,10));dc.DrawLine(pen,new(14,10),new(28,16));}
            else if(command=="Edit Section")
            {dc.DrawLine(pen,new(2,22),new(8,22));dc.DrawLine(pen,new(8,22),new(8,18));dc.DrawLine(pen,new(8,18),new(16,16));dc.DrawLine(pen,new(16,16),new(24,18));dc.DrawLine(pen,new(24,18),new(24,22));dc.DrawLine(pen,new(24,22),new(30,22));}
            else if(command=="Road Manager")
            {for(int y=7;y<29;y+=8){dc.DrawRectangle(blue,null,new System.Windows.Rect(3,y,4,4));dc.DrawLine(pen,new(11,y+2),new(29,y+2));}}
            else
            {dc.DrawLine(pen,new(4,29),new(11,3));dc.DrawLine(pen,new(28,29),new(21,3));for(int y=5;y<30;y+=8)dc.DrawLine(pen,new(16,y),new(16,y+4));}
        }
        var image=new System.Windows.Media.DrawingImage(group);image.Freeze();return image;
    }
}
