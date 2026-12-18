using System.IO;
using RoadDesigner.Core.CrossSection;
using RoadDesigner.Core.Models;
namespace RoadDesigner.UI.Services;
public sealed class SectionPreset
{
    public int Version { get; set; }=1;
    public string Name { get; set; }="Custom section";
    public TypicalSection Section { get; set; }=TypicalSection.Preset("Urban Road");
    public override string ToString()=>Name;
}
public sealed class SectionLibrary(string? directory=null)
{
    readonly string folder=directory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RevitRoadDesigner","Sections");
    public List<SectionPreset> Load()
    {
        var list=new[]{"Urban Road","Rural Road","Pedestrian Road"}.Select(n=>new SectionPreset{Name=n,Section=TypicalSection.Preset(n)}).ToList();
        if(!Directory.Exists(folder))return list;
        foreach(var path in Directory.EnumerateFiles(folder,"*.json"))
        {
            var preset=RoadJson.Read<SectionPreset>(File.ReadAllText(path));
            if(preset.Version!=1)throw new InvalidDataException($"Section '{path}' has unsupported version {preset.Version}.");
            preset.Section.Validate();list.RemoveAll(p=>p.Name.Equals(preset.Name,StringComparison.OrdinalIgnoreCase));list.Add(preset);
        }
        return list.OrderBy(p=>p.Name).ToList();
    }
    public void Save(string name,TypicalSection section)
    {
        name=name.Trim();if(name.Length==0||name.Length>80)throw new ArgumentException("Section name must contain 1–80 characters.");section.Validate();
        Directory.CreateDirectory(folder);
        string key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name.ToUpperInvariant())));
        var path=Path.Combine(folder,key+".json");var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,RoadJson.Write(new SectionPreset{Name=name,Section=RoadJson.Clone(section)}));File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
