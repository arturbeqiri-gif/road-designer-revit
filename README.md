# Revit Road Designer

Local, parametric road design for Revit. Draw or pick an alignment, edit the profile and section, preview, then explicitly Apply to Revit. **Both editable native Floors and DirectShape output are available.** Existing roads keep their saved mode; new roads default to EditableFloors. [Output selection and limits](docs/DUAL_OUTPUT.md).

**Active target: Revit 2027 (.NET 10).** Revit 2026 configurations remain in the source for historical compatibility; current development/testing/installation targets 2027 only.

**Intersections and branches:** Road Manager → Intersections / branches. Create T, Y and X connections, set return radius/setback, preview and apply the connected network. [Exact workflow and limits](docs/JUNCTIONS.md).

The curved-approach correction supports circular/straight approaches, automatic distance fitting and short branch overruns. Invalid settings keep a road context visible instead of an empty viewer; Refresh recalculates the junction. Save the current RVT before restarting Revit to load an updated build.

**Clean plan graphics:** new components use outline-only plan representations. For existing roads/intersections, use Road Manager → Clean road plan. [Scope and usage](docs/PLAN_GRAPHICS.md).

**Road editing workflow: [Update 02](docs/UPDATE_02.md).**

**Mixed sections and deletion:** Urban/Rural/Pedestrian connections support different curb/sidewalk configurations. Road Manager detects missing model geometry and can delete a road together with its connections; surviving neighbors are marked for regeneration. [Workflow and limits](docs/MIXED_JUNCTIONS_AND_DELETE.md).

**Sidewalk contact and slabs:** missing curbs and sidewalks terminate on the rounded return while gutters continue through it. Sidewalk elevations transition from before the radius tangent. When the component layout matches, the sidewalk width changes smoothly around the return. Compatible pavement halves form one Floor/DirectShape per interval across the axis. Dependent spot elevations/coordinates are restored during regeneration. [Current behavior and testing](docs/ANNOTATIONS_AND_SIDEWALK_CONTACT.md).

## Build and install

Windows, .NET SDK 10 and installed Revit APIs are required. The installed Revit 2026 API targets .NET 8; Revit 2027 targets .NET 10. Core targets .NET 8 and has no Autodesk dependencies. No third-party runtime dependencies, paid libraries, network services or cloud processing.

```powershell
dotnet build src/RoadDesigner.Revit -c Revit2027
dotnet run --project tests/RoadDesigner.Core.Tests -c Release
dotnet run --project tests/RoadDesigner.UI.Tests -c Revit2027
powershell -NoProfile -ExecutionPolicy Bypass -File installer/Install.ps1 -Version 2027
```

`-ExecutionPolicy Bypass` applies only to that installer process. APIs default to `C:\Program Files\Autodesk\Revit <year>`; override with `/p:RevitApiPath=...`. Reference DLLs are never distributed. The installer checks the four package files and reuses an identical installation. It verifies new files before switching the single add-in manifest. Superseded packages move to the project's ignored artifacts folder. An open Revit session keeps its loaded files until exit. A one-time PowerShell helper waits for that session to close before archiving the retired package. Restart Revit to load new binaries. To uninstall, close Revit and remove the RevitRoadDesigner.addin manifest and its referenced binary directory.

## Use

1. Open a plan view. A new road starts at the active level (zero without a level). Branches use the parent profile near the connection. Edit the design elevations before applying.
2. Open Plugins Turo → Road Designer. Road Manager lists the saved segments. Select **+ Create new segment**, then choose Draw axis by points or Pick existing lines/arcs. Drawing supports snaps and automatic tangent radius fillets. Press Esc to finish the picked chain. Pick mode accepts connected Model/Detail Lines and tangent circular arcs.
3. Vertical profile: red is the design elevation. Teal sections show the crossing road, its station and axis elevation. Green shows the current Toposolid surface from the project and loaded Revit links. Drag or double-click to add points; edit exact station/elevation/grade values in the table. Select an interior point → Add / edit vertical curve, or Smooth all PVIs. Curves are parabolic. Wheel zooms, middle drag pans, Fit resets.
4. Section library & editor: choose a preset → Use selected section. Edit independent left/right widths, slopes, offsets, thicknesses and materials. Save a named section to the library for reuse. Open **Section library** in Road Manager to manage presets without selecting a road.
5. Plan / 3D preview: choose Plan for a technical 2D drawing. The plan shows every saved Road Designer road. Click a section line or station label on any road to edit its cross slopes against the nearby road’s longitudinal profile. Dashed grey outlines and sections show the original road inside intersection trims. Click the diamond intersection label and choose **Remove intersection** to save your edits, delete the junction and regenerate its roads. Edit left and right slopes and transition lengths, then choose Save section to update the draft or Apply road to Revit to generate the complete road or network. Generation checks the pavement surface near both lane edges at each slope station. A mismatch rolls back the update. Clear an override to restore the interpolated value. Zoom with the wheel, drag to pan and use Fit view to reset. In 3D, inspect the corridor, orbit/pan/zoom, or use Plan. In Alignment & output, choose EditableFloors for native components where supported, or DirectShape for all components with clean plan outlines. Intersections have an output selector for the connected network.
   Terrain is read only for profile display. The active section, nearby longitudinal reference and typical section at the axis start show terrain where survey coverage exists. Excavation and fill are suspended. Regeneration replaces old road-owned fill and excavation drivers along with the old road geometry.
6. Save definition persists a draft without changing model geometry. Apply to Revit generates it. Manual geometry changes detected on later updates require Preserve, Replace, or Cancel; protected components are left unchanged until protection is cleared.
7. Road Manager selects, zooms, previews, edits, regenerates, duplicates, deletes and exports design-mesh quantities. Generated native Floors support manual Revit edits and change detection. Save the RVT to retain definitions, output mode and protection.
8. Open **Parking** in Road Manager and select a segment in the network plan. Add a zone and pick its first station. Enter the stall count to calculate the end station, or enter both stations directly. Choose parallel, perpendicular or angled stalls. Parking can follow the uninterrupted side of a junction. The parking surface and adjoining curbs, gutters and sidewalks are generated as Floors. Paint remains a separate solid.

See [manual verification](docs/MANUAL_TEST.md), [implementation and limits](docs/IMPLEMENTATION.md), and [roadmap](docs/ROADMAP.md).
