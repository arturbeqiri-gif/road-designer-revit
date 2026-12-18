# Current output update

Native Floor output has been restored alongside clean-plan DirectShape output for Revit 2027. See [DUAL_OUTPUT.md](DUAL_OUTPUT.md) for the active behavior; the following initial implementation notes are historical.

# Phase 1 implementation and limits

These notes describe the initial baseline. **[Update 02](UPDATE_02.md) supersedes the alignment, section-library, profile-control, viewer, native-floor and update-protection descriptions below.** Baseline limitations that are not explicitly replaced still apply.

## Implemented

- Five ribbon commands; modal WPF editors with a view model, local undo snapshots, exact value grids and custom-drawn previews. All Revit access executes on the command thread. There are no modeless API callbacks; External Events are required before introducing modeless windows.
- Analytic horizontal lines/arcs, automatic chain ordering, direction reversal, continuous metric stationing, tangent/offset evaluation, connection/overlap validation and adaptive sampling. Coordinates are local XY metres; elevations are absolute internal-origin metres. Completed solids are translated to project XY in internal feet.
- Toposolid top-face triangulation and XY barycentric elevation sampling. Highest coincident top triangle wins. No terrain edits or view-dependent raycasts. Sampling outside the terrain fails explicitly. Existing ground is refreshed on profile editing and generation.
- Proposed polyline/parabolic profile independent of generated geometry. Immediate plotting, point dragging/add/delete, numeric station/elevation/curve editing, gradient labels, zoom/pan/fit, excessive-grade warnings, non-overlap validation.
- Independent left/right slab components, curb elevation steps, Urban/Rural/Pedestrian presets, material names, reorder/mirror and preset files. Rural preset currently has lanes/shoulders only; daylight geometry is Phase 2.
- Closed triangulated component meshes, typically 50 m chunks rather than elements per sample. Strict Revit Solid/Abort tessellation prevents silent mesh fallback. Each generated DirectShape has material and versioned Extensible Storage metadata (road UUID/name, component, stations, length, surface area, verified Revit solid volume), plus readable Comments. Generic Models is used for reliable consistent category support. Metadata is not exposed as schedulable shared parameters yet.
- Road definitions live in versioned Extensible Storage on DataStorage, with stable UUID, terrain UniqueId, analytic alignment, profile, section, sampling and generated UniqueIds. Unsupported versions fail explicitly. Regeneration builds all replacements before removing only owned DirectShapes; transaction group rolls back failures.
- Road Manager and CSV. CSV reports current **design mesh** surface/volume quantities, which can differ from the last generated model if pending edits exist. It excludes earthworks. Revit solid volume is stored on actual generated components separately.

## Remaining limits

- Alignment editing in this MVP changes direction and stationing/settings. Replace/reselect alignment, point-picked alignments and automatic radius fillets are not yet exposed. Draw tangent arcs with Revit tools. Sharp joins above 1 degree are rejected. Closed loops and branches are unsupported.
- Profile table includes relative station, interpolated existing elevation, design elevation, outgoing gradient and curve length. Editing outgoing gradient adjusts the following PVI elevation. Cut/fill shading is a visual centreline difference, not an earthwork quantity. Explicit vertical exaggeration and keyboard editing tools remain UI follow-up work.
- Component rendering is slab-based. Curb width, step offset and thickness model the curb. No complex gutter/curb catalog. Layer records are reserved in the model; nonempty layers are rejected until Phase 2 implements them. No separate binder/base/subbase or daylight solids yet. Daylight intersection math is independently tested only.
- Terrain triangle lookup is a bounded scan, not a spatial index; large complex terrain can be slow. Curved terrain faces are sampled from their Revit triangulation. Arc and profile solids are piecewise planar within configurable sampling/chord tolerances, rather than exact curved BReps.
- Offset intersection checks cover individual sampled boundary paths and inside radius; they are not a complete global solid collision solver. Complex near-return alignments need further validation. 100 km and 100 m section-width limits bound MVP input, but large projects still need performance testing.
- Profiles and section edits require explicit Generate / Update. Changes to source Model Lines are not tracked automatically. Terrain changes are resampled on generation. Manually removed geometry is recovered on regeneration, but Manager does not automatically mark it missing.
- Road Manager min/max elevations are sampled estimates. Preset file IO errors should be handled more consistently. Undo does not capture road-name or sampling text edits. No modeless editor, drafting views, schedules, proposed terrain, earthwork quantities or Phase 4 features.

## API verification

Both installed `RevitAPI.xml` / `RevitAPIUI.xml` files and actual compilation against each year's DLLs were used. Revit calls include HostObjectUtils.GetTopFaces, Face.Triangulate, Toposolid.Create (test fixture only), TessellatedShapeBuilder Solid/Abort, SolidUtils.CreateTransformed, DirectShape.SetShape, SchemaBuilder/Entity, DataStorage, Transaction and TransactionGroup. No API shims or invented methods. Reference resolution treats Autodesk assemblies as externally resolved to avoid scanning Revit's private host dependency tree.

## Automated checks

Core tests are a dependency-free executable: `dotnet run --project tests/RoadDesigner.Core.Tests -c Release`. It returns nonzero on any failure; `dotnet test` is not the runner. Host tests are a separate opt-in application project under tests, never installed with production. They execute once at Idling in a fresh Revit instance, create a new test document, create a sloped Toposolid, generate a ~200 m straight/arc road, update width/elevation, check unrelated element and terrain preservation, save/reopen and regenerate. Results and RVT live under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\<year>`. Host tests do not validate every editor gesture.
