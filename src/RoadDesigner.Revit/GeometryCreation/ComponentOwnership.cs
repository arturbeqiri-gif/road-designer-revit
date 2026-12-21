using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Revit.GeometryCreation;

public static class ComponentOwnership
{
    public static readonly Guid MetadataId=new("76f7554e-88f9-4927-8ddf-91a7ee2d47e7");
    public static Schema Schema
    {
        get{var s=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(MetadataId);if(s!=null)return s;var b=new SchemaBuilder(MetadataId);b.SetSchemaName("RoadDesignerComponentV1");b.AddSimpleField("Json",typeof(string));return b.Finish();}
    }
    public static Guid? RoadId(Element element)
    {
        var entity=element.GetEntity(Schema);if(!entity.IsValid())return null;
        try{using var json=System.Text.Json.JsonDocument.Parse(entity.Get<string>("Json"));return json.RootElement.GetProperty("RoadId").GetGuid();}catch(System.Text.Json.JsonException){return null;}catch(KeyNotFoundException){return null;}
    }
    // Canonical actual geometry, rather than Element.VersionGuid (which also changes on metadata edits).
    public static string Signature(Element element)
    {
        var entries=new List<string>();
        string Point(XYZ p)=>string.Join(",",new[]{p.X,p.Y,p.Z}.Select(v=>Math.Round(v,6).ToString("F6",CultureInfo.InvariantCulture)));
        void Geometry(GeometryElement geometry)
        {
            foreach(var item in geometry)
            {
                if(item is GeometryInstance instance){Geometry(instance.GetInstanceGeometry());continue;}
                if(item is not Solid solid)continue;
                foreach(Face face in solid.Faces)
                {
                    var mesh=face.Triangulate();
                    for(int i=0;i<mesh.NumTriangles;i++){var t=mesh.get_Triangle(i);entries.Add(face.MaterialElementId.Value+":"+string.Join(";",Enumerable.Range(0,3).Select(j=>Point(t.get_Vertex(j))).OrderBy(p=>p,StringComparer.Ordinal)));}
                }
            }
        }
        using var options=new Options{DetailLevel=ViewDetailLevel.Fine};var geometry=element.get_Geometry(options);if(geometry!=null)Geometry(geometry);
        if(element is Floor floor){entries.Add("TYPE:"+floor.GetTypeId().Value);var type=(FloorType)element.Document.GetElement(floor.GetTypeId());var layers=type.GetCompoundStructure()?.GetLayers();if(layers!=null)foreach(var layer in layers)entries.Add($"LAYER:{layer.Width.ToString("R",CultureInfo.InvariantCulture)}:{layer.MaterialId.Value}");}
        entries.Sort(StringComparer.Ordinal);return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",entries))));
    }
    public static List<GeneratedComponent> Modified(Document doc,RoadDefinition road)=>road.GeneratedComponents.Where(r=>!road.PreservedComponentIds.Contains(r.ComponentId)&&doc.GetElement(r.UniqueId) is { } e&&(e is not Floor||r.MustRemainFloor||road.GeometryMode==GeometryMode.EditableFloors)&&RoadId(e)==road.Id&&Signature(e)!=r.GeometrySignature).ToList();
}
