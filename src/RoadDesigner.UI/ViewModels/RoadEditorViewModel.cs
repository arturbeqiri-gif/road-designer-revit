using System.ComponentModel;
using RoadDesigner.Core.Models;
namespace RoadDesigner.UI.ViewModels;
public sealed class RoadEditorViewModel : INotifyPropertyChanged
{
    public RoadDefinition Road { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    private readonly Stack<string> undo = new(), redo = new();
    public RoadEditorViewModel(RoadDefinition road) => Road = RoadJson.Clone(road);
    public void Checkpoint() { undo.Push(RoadJson.Write(Road)); redo.Clear(); }
    public void Undo() { if(undo.Count==0)return; redo.Push(RoadJson.Write(Road)); Road=RoadJson.Read<RoadDefinition>(undo.Pop()); Changed(); }
    public void Redo() { if(redo.Count==0)return; undo.Push(RoadJson.Write(Road)); Road=RoadJson.Read<RoadDefinition>(redo.Pop()); Changed(); }
    public void Changed() { Road.NeedsUpdate=true; }
    public void Rebind()=>PropertyChanged?.Invoke(this,new(nameof(Road)));
}
