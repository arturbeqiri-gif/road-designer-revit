using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RoadDesigner.Core.Alignment;
using RoadDesigner.Core.Geometry;
using RoadDesigner.UI.Views;
namespace RoadDesigner.Revit.Services;

public static class AlignmentPicker
{
    public static HorizontalAlignment? Pick(UIApplication app,V3 origin)
    {
        var dialog=new TaskDialog("Road alignment"){MainInstruction="Draw an axis or pick existing lines",MainContent="Draw in a plan view with Revit snaps. Direction changes receive tangent circular curves of the radius you specify.",CommonButtons=TaskDialogCommonButtons.Cancel};
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Draw axis by points","Pick a connected chain. Esc finishes after at least two points.");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Pick existing lines / arcs","Model Lines or Detail Lines in the active document.");
        var choice=dialog.Show();
        if(choice==TaskDialogResult.CommandLink1)return Draw(app,origin);
        if(choice!=TaskDialogResult.CommandLink2)return null;
        var ui=app.ActiveUIDocument;var doc=ui.Document;
        var references=ui.Selection.PickObjects(ObjectType.Element,new CurveFilter(),"Pick connected lines and tangent circular arcs, then Finish");
        V2 P(XYZ p)=>new(Metric.ToMetres(p.X)-origin.X,Metric.ToMetres(p.Y)-origin.Y);
        var segments=new List<AlignmentSegment>();
        foreach(var reference in references)
        {
            var c=((CurveElement)doc.GetElement(reference)).GeometryCurve;
            if(Math.Abs(c.GetEndPoint(0).Z-c.GetEndPoint(1).Z)>0.001)throw new ArgumentException("Alignment lines must be horizontal.");
            var segment=new AlignmentSegment{Start=P(c.GetEndPoint(0)),End=P(c.GetEndPoint(1))};
            if(c is Arc a){if(Math.Abs(a.Normal.Z)<0.999999)throw new ArgumentException("Arcs must lie in a horizontal plane.");segment.Center=P(a.Center);segment.Sweep=Math.Sign(a.Normal.Z)*a.Length/a.Radius;}
            segments.Add(segment);
        }
        return HorizontalAlignment.Order(segments);
    }
    static HorizontalAlignment? Draw(UIApplication app,V3 origin)
    {
        var ui=app.ActiveUIDocument;var doc=ui.Document;
        if(doc.ActiveView is not ViewPlan view)throw new ArgumentException("Open a plan view before drawing an alignment.");
        double? radius=NumberDialog.Ask(null,"Horizontal curves","Tangent curve radius at direction changes (m)",20);if(radius==null)return null;
        if(radius<0)throw new ArgumentException("Radius cannot be negative.");
        var points=new List<V2>();var xyz=new List<XYZ>();
        using var group=new TransactionGroup(doc,"Temporary road alignment preview");group.Start();
        try
        {
            SketchPlane sketch;
            using(var tx=new Transaction(doc,"Create temporary drawing plane")){tx.Start();sketch=SketchPlane.Create(doc,Plane.CreateByNormalAndOrigin(XYZ.BasisZ,new XYZ(0,0,view.GenLevel?.Elevation??0)));view.SketchPlane=sketch;tx.Commit();}
            while(true)
            {
                XYZ picked;
                try{picked=ui.Selection.PickPoint(ObjectSnapTypes.Endpoints|ObjectSnapTypes.Midpoints|ObjectSnapTypes.Intersections|ObjectSnapTypes.Nearest,$"Road axis: pick point {points.Count+1}. Esc finishes (minimum two points).");}
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){break;}
                var p=new XYZ(picked.X,picked.Y,view.GenLevel?.Elevation??0);
                if(xyz.Count>0&&p.DistanceTo(xyz[^1])<Metric.ToFeet(0.01))continue;
                if(xyz.Count>0){using var tx=new Transaction(doc,"Preview axis segment");tx.Start();doc.Create.NewModelCurve(Line.CreateBound(xyz[^1],p),sketch);tx.Commit();}
                xyz.Add(p);points.Add(new(Metric.ToMetres(p.X)-origin.X,Metric.ToMetres(p.Y)-origin.Y));
            }
        }
        finally{group.RollBack();}
        return points.Count<2?null:AlignmentDrawing.FromPoints(points,radius.Value);
    }
    sealed class CurveFilter:ISelectionFilter
    {
        public bool AllowElement(Element e)=>e is CurveElement c&&(c.GeometryCurve is Line||c.GeometryCurve is Arc);
        public bool AllowReference(Reference r,XYZ p)=>false;
    }
}
