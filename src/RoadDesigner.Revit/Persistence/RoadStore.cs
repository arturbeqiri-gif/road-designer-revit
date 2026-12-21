using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RoadDesigner.Core.Models;
using RoadDesigner.Revit.GeometryCreation;
namespace RoadDesigner.Revit.Persistence;
public static class RoadStore
{
    public const string ApplicationId="RevitRoadDesigner";
    static readonly Guid SchemaId=new("b298f7fa-1224-4e34-93dd-77a531194f8c");
    static Schema Schema
    {
        get
        {
            var s=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaId);if(s!=null)return s;
            var b=new SchemaBuilder(SchemaId);b.SetSchemaName("RoadDesignerDefinitionV1");b.SetReadAccessLevel(AccessLevel.Public);b.SetWriteAccessLevel(AccessLevel.Public);b.AddSimpleField("Json",typeof(string));return b.Finish();
        }
    }
    public static List<(DataStorage Storage,RoadDefinition Road)> All(Document doc)
    {
        var result=new List<(DataStorage,RoadDefinition)>();
        foreach(DataStorage d in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)))
        {
            var e=d.GetEntity(Schema);if(!e.IsValid())continue;
            var road=RoadJson.Read<RoadDefinition>(e.Get<string>("Json"));
            if(road.SchemaVersion is not (1 or RoadDefinition.ParkingSchemaVersion))
                throw new InvalidOperationException($"Road '{road.Name}' uses unsupported schema {road.SchemaVersion}.");
            result.Add((d,road));
        }
        return result;
    }
    public static void Save(Document doc,RoadDefinition road)
    {
        var storage=All(doc).FirstOrDefault(x=>x.Road.Id==road.Id).Storage??DataStorage.Create(doc);
        if(road.ParkingZones.Count>0)road.SchemaVersion=RoadDefinition.ParkingSchemaVersion;
        var e=new Entity(Schema);e.Set("Json",RoadJson.Write(road));storage.SetEntity(e);
    }
    public static List<ElementId> Owned(Document doc,RoadDefinition road)
    {
        var ids=new HashSet<ElementId>(new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(ComponentOwnership.MetadataId)).WhereElementIsNotElementType().Where(e=>ComponentOwnership.RoadId(e)==road.Id).Select(e=>e.Id));
        foreach(var e in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(e=>e.ApplicationId==ApplicationId&&e.ApplicationDataId==road.Id.ToString()))ids.Add(e.Id);
        return ids.ToList();
    }
    public static void Delete(Document doc,RoadDefinition road)
    {
        var ids=Owned(doc,road);var storage=All(doc).FirstOrDefault(x=>x.Road.Id==road.Id).Storage;if(storage!=null)ids.Add(storage.Id);
        var allowed=RoadGeometryDeletion.KnownElements(doc,[road]);allowed.UnionWith(ids);
        RoadGeometryDeletion.Delete(doc,ids,allowed);
    }
}
