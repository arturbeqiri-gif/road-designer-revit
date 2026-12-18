# Revit Road Designer

Local, parametric road design for Revit. Draw or pick an alignment, sample a Toposolid, edit the profile and section, preview, then explicitly Apply to Revit. **Both editable native Floors and DirectShape output are available.** Existing roads keep their saved mode; new roads default to EditableFloors. [Output selection and limits](docs/DUAL_OUTPUT.md).

**Active target: Revit 2027 (.NET 10).** Revit 2026 configurations remain in the source for historical compatibility; current development/testing/installation targets 2027 only.

**Intersections and branches:** Road Manager → Intersections / branches. Create T, Y and X connections, set return radius/setback, preview and apply the connected network. [Exact workflow and limits](docs/JUNCTIONS.md).

The curved-approach correction supports circular/straight approaches, automatic distance fitting and short branch overruns. Invalid settings keep a road context visible instead of an empty viewer; Refresh recalculates the junction. Save the current RVT before restarting Revit to load an updated build.

**Clean plan graphics:** new components use outline-only plan representations. For existing roads/intersections, use Road Manager → Clean road plan. [Scope and usage](docs/PLAN_GRAPHICS.md).

**Road editing workflow: [Update 02](docs/UPDATE_02.md).**

**Mixed sections and deletion:** Urban/Rural/Pedestrian connections support different curb/sidewalk configurations. Road Manager detects missing model geometry and can delete a road together with its connections; surviving neighbors are marked for regeneration. [Workflow and limits](docs/MIXED_JUNCTIONS_AND_DELETE.md).

**Sidewalk contact and slabs:** the sidewalk fills the pocket up to the crossing curb, following its original outside edge; compatible pavement halves form one Floor/DirectShape per interval across the axis. Dependent spot elevations/coordinates are restored during regeneration. [Current behavior and testing](docs/ANNOTATIONS_AND_SIDEWALK_CONTACT.md).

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

1. Open a plan view. Terrain is optional. With no ground samples a new road starts at the active level (zero without a level). Branches use the parent profile near the connection. Edit the design elevations before applying.
2. Road Designer → Create Road. Choose a Toposolid or design without terrain when prompted, then choose Draw axis by points or Pick existing lines/arcs. Drawing supports snaps and automatic tangent radius fillets; Esc finishes the picked chain. Pick mode accepts connected Model/Detail Lines and tangent circular arcs.
3. Vertical profile: green is sampled terrain; red is proposed elevation. Drag or double-click to add points; edit exact station/elevation/grade values in the table. Select an interior point → Add / edit vertical curve, or Smooth all PVIs. Curves are parabolic. Wheel zooms, middle drag pans, Fit resets.
4. Section library & editor: choose a preset → Use selected section. Edit independent left/right widths, slopes, offsets, thicknesses and materials. Save a named section to the library for reuse. Ribbon Edit Section also opens the library independently of an existing road.
5. Plan / 3D preview: choose Plan for a technical 2D drawing. Click a blue section line or station label to open its cross section. Edit left and right slopes and transition lengths, then choose Save section to update the draft or Apply road to Revit to generate the complete road or network. Generation checks the pavement surface near both lane edges at each slope station. A mismatch rolls back the update. Clear an override to restore the interpolated value. Zoom with the wheel, drag to pan and use Fit view to reset. In 3D, inspect the corridor and terrain, orbit/pan/zoom, or use Plan. In Alignment & output, choose EditableFloors for native components where supported, or DirectShape for all components with clean plan outlines. Intersections have an output selector for the connected network.
   **Terrain contact on Apply.** Use EditableFloors for native excavation. Apply also affects previously linked terrain when regenerating older roads. In Alignment & output, detach terrain before applying to remove generated terrain contact or select a different Toposolid. Native excavations follow supported floor footprints. Where ground lies lower, separate road-owned DirectShape fill solids bridge the gap within the intersection of the road footprint and the sampled terrain. No side grading or fill beyond the terrain boundary. Markings are excluded. DirectShape components and unsupported floor fallbacks can leave uncut overlaps. Check generation notes and sections after applying. Preview and Save definition do not perform earthworks. Check that the Toposolid extends below the road underside. Excavation through the full thickness can leave an opening. The plugin does not deepen the entire site.
6. Save definition persists a draft without changing model geometry. Apply to Revit generates it. Manual geometry changes detected on later updates require Preserve, Replace, or Cancel; protected components are left unchanged until protection is cleared.
7. Road Manager selects, zooms, previews, edits, regenerates, duplicates, deletes and exports design-mesh quantities. Generated native Floors support manual Revit edits and change detection. Save the RVT to retain definitions, output mode and protection.

See [manual verification](docs/MANUAL_TEST.md), [implementation and limits](docs/IMPLEMENTATION.md), and [roadmap](docs/ROADMAP.md).
