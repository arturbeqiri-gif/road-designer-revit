using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Junctions;
using RoadDesigner.Core.Models;
namespace RoadDesigner.Revit.Persistence;
public static class JunctionStore
{
    static readonly Guid SchemaId=new("577127a5-dc40-444f-9a26-7fc5081b21a8");
    static Schema Schema
    {
        get{var s=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaId);if(s!=null)return s;var b=new SchemaBuilder(SchemaId);b.SetSchemaName("RoadDesignerJunctionV1");b.AddSimpleField("Json",typeof(string));return b.Finish();}
    }
    public static List<(DataStorage Storage,JunctionDefinition Definition)> All(Document doc)
    {
        var result=new List<(DataStorage,JunctionDefinition)>();foreach(DataStorage storage in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)))
        {var entity=storage.GetEntity(Schema);if(!entity.IsValid())continue;var definition=RoadJson.Read<JunctionDefinition>(entity.Get<string>("Json"));if(definition.Version is not (1 or JunctionDefinition.MultiRoadVersion))throw new InvalidOperationException("Unsupported intersection schema; data was not changed.");result.Add((storage,definition));}return result;
    }
    public static void Save(Document doc,JunctionDefinition junction)
    {var storage=All(doc).FirstOrDefault(x=>x.Definition.Id==junction.Id).Storage??DataStorage.Create(doc);var e=new Entity(Schema);e.Set("Json",RoadJson.Write(junction));storage.SetEntity(e);}
    public static void DeleteDefinition(Document doc,Guid id){var storage=All(doc).FirstOrDefault(x=>x.Definition.Id==id).Storage;if(storage!=null)doc.Delete(storage.Id);}
}
