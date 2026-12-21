using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
using RoadDesigner.UI.ViewModels;

namespace RoadDesigner.UI.Views;

public sealed class ParkingWindow : Window
{
    readonly ParkingPanel panel;
    public bool Generate { get; private set; }
    public List<RoadDefinition> EditedRoads=>panel.EditedRoads;

    public ParkingWindow(IReadOnlyList<RoadDefinition> roads,IReadOnlyList<JunctionDefinition> junctions)
    {
        Title="Road Designer — Parking";Width=1250;Height=850;MinWidth=900;MinHeight=650;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brushes.WhiteSmoke;
        var root=new DockPanel();Content=root;
        var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        panel=new(new RoadEditorViewModel(roads[0]),roads.Skip(1).ToList(),junctions,showNetwork:true);
        root.Children.Add(panel);
        RoadEditor.Button(footer,"Cancel",Close);
        RoadEditor.Button(footer,"Save definitions",()=>Finish(false));
        RoadEditor.Button(footer,"Apply to Revit",()=>Finish(true));
        Loaded+=(_,_)=>panel.Open();
    }

    void Finish(bool generate)
    {
        if(!panel.CommitPending())return;
        if(panel.HasParkedDrafts&&MessageBox.Show(this,
            "Other segments have unfinished parking drafts. Save the valid changes and discard those drafts?",
            "Parking drafts",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        Generate=generate;DialogResult=true;
    }
}
