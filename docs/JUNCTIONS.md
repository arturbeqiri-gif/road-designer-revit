# Intersections and branches — Update 03

**Current output supports EditableFloors and DirectShape.** Use Geometry output for connected network to switch the whole connected network on Apply. [Current output behavior](DUAL_OUTPUT.md).

## Update 04 section controls

Ordered outer bands including gutters and planting strips follow the return. Bands missing on one approach taper towards that approach. The combined width of all outer bands must fit inside the return radius with 0.1 m clearance. The junction uses evaluated local pavement heights on both cut lines. A slope transition may extend into the junction. Keep its control station and driveway ramps outside the trimmed interval.

## Curved-approach and preview correction

**Later correction:** mixed Urban/Rural/Pedestrian sections now taper optional curb/sidewalk returns, and Manager deletion can detach a road's intersections even after its model geometry is gone. See [MIXED_JUNCTIONS_AND_DELETE.md](MIXED_JUNCTIONS_AND_DELETE.md) for the current behavior and acceptance procedure.

Straight and circular horizontal approaches are now supported through the junction. Tangent curb-return centres are solved against the actual offset alignment curves; cut planes use each road's actual tangent. The pavement uses a centre fan where visible, or a constrained polygon triangulation for a concave curved outline. Native Floor split lines follow that triangulation. Very tight curves or impossible tangent radii still fail visibly.

**Automatically fit approach distances** is enabled by default. The plug-in fits each approach around the return and within the available road length. Nearby intersections can shorten the facing approaches while preserving the fitted curb radii. When there is insufficient room for the preferred connecting segment, the two intersections can meet at the same road cross section. The status shows the actual distances and any shared section. Disable automatic fitting to require the exact requested distance.

**Treat a short branch overrun as a T connection** is enabled by default. If the second road extends only a short distance through the trunk before ending, that short tail can be excluded from generated geometry. The source alignment and stationing are retained, and the omitted length is reported. Disable this option for an intentional four-arm crossing.

Invalid settings now retain the selected roads in a **ROAD CONTEXT ONLY** preview, with the error visible and Apply disabled. Refresh preview actually reruns intersection calculations, numeric changes trigger the preview, and orbit/zoom are retained while editing. The terrain checkbox is hidden in the network view because network terrain rendering is not available.

Regression coverage reproduces the screenshot pattern: a curved trunk, intersection stations approximately 25.102/11.552 m, 6 m radius and 3 m requested approach distance. It checks tangent returns, closed meshes, 3D seams, native Floor generation, save/reopen/regeneration, valid preview, invalid-settings context and Refresh recovery. The test is a constructed reproduction; the copied last-saved user RVT contained no stored roads, so unsaved in-memory road definitions were not available to the fixture.

The original release notes below describe the first straight-only implementation. The curved-approach and preview descriptions in this section supersede those restrictions.

## Use in Revit

Restart Revit after installing. **Road Designer → Road Manager → Intersections / branches** opens the connection editor without adding extra ribbon commands.

1. Choose the first/main road and the second/branch road. Axes may cross (X), or one road endpoint may meet the other's interior (T or oblique Y). Pick the correct candidate if the axes meet more than once. Nearby endpoints can snap to the trunk within the specified tolerance; the stored road alignment itself is not moved.
2. Set **curb return radius** and **approach setback** in metres. Defaults are 6 m and 25 m. Setback is the distance along each road from the intersection to the shared cut section. Sharp/acute angles require more setback or a smaller radius.
3. **Match branch endpoint elevation to trunk** changes the branch's endpoint design elevation in the draft network. It does not change the existing terrain. With matching disabled, or for X crossings, centre elevations must agree within the configured tolerance (default 0.25 m). Grade-separated crossings are rejected rather than joined automatically.
4. Inspect the Plan/3D preview. It shows every road/junction in the connected component that will regenerate. Each junction has a local graded pavement patch, rounded curb returns and sidewalk returns where those components exist. The displayed maximum pavement triangle slope warns above 12%; slopes above 25% add an explicit steep-pavement note. Finite steep surfaces can be applied for review; vertical or degenerate faces are rejected. Interior diagonals are adjusted to reduce artificial slope spikes while preserving boundary coordinates and elevations.
5. **Apply network to Revit** trims road components at the shared cut sections and generates the intersection components. All connected road definitions, intersection definitions and model changes form one rollback/undo group. Cancel leaves the model unchanged.
6. Select a saved intersection to edit its radius, setback or location. Use **New** for another road pair. Existing connections cannot be reassigned to a different pair implicitly.

### Draw a branch

Select the first/main road, then **Draw a new branch from the first road**. Draw or pick the branch alignment in a plan view, meeting the trunk axis. The branch inherits terrain, section and output mode from the trunk. Its road editor opens for profile adjustments. Save the definition (or explicitly generate it), then the connection editor reopens with the trunk and new branch selected. Preview and apply the connection.

When drawing, first pick the trunk connection point and draw away from it, or draw toward it and end there. An endpoint slightly short of/past the trunk can use endpoint snapping. A branch still needs enough length beyond the setback.

### Editing connected roads

Apply/Generate on a road with junctions automatically replans and regenerates its connected network. The main/branch references and analytic axes remain independent, and their source definitions remain editable. Save definition stores a draft without generating the network; Apply updates geometry.

Protected manual components block network changes: a frozen original slab cannot be trimmed safely around a new intersection. Clear protection in that road's Alignment & output tab first if you want to regenerate it. New manual geometry changes on roads or junction patches require explicit **Replace detected manual changes**, or Cancel. Network generation does not silently discard those changes.

### Remove a connection

Choose the saved intersection → **Remove connection**. After confirmation, its patch/returns are removed and participating roads are regenerated without that trim. If the roads still cross, their now-independent original geometry may overlap; removal does not redesign or delete the roads. Revit may report those independent native Floor overlaps. Remove connections before deleting a participating road from Road Manager. Duplicate road creates an independent definition without copying its intersection memberships.

## Geometry and persistence

- Analytic line/arc axis intersections and nearest endpoint projection locate candidates in world XY. Junction geometry is calculated in a local coordinate frame.
- The first release supports straight approaches throughout the setback. Circular arcs elsewhere on the roads remain supported. T and oblique Y have three arms; X has four. Two endpoints forming only a two-arm bend are explicitly rejected.
- Ordinary corridor sampling includes cut stations and omits the complete open connection interval. Lanes, shoulders, curbs and sidewalks terminate on those cut planes. Core seam tests compare all top/bottom seam coordinates in 3D, including reversed alignments and grades.
- Pavement cut lines include crown and component breakpoints. The central graded slab uses a verified star-shaped boundary and a centre fan; curb returns are tangent circular fillets sampled to a small chord tolerance. The pavement surface is continuous and piecewise planar, not a civil-design optimized grading solution.
- Curbs and sidewalks follow the return edge with matching approach widths, rises, slopes and thicknesses. Width/height can blend between the two connected sides. Where both sides omit a component, it is omitted. Mixed curb/sidewalk presence is rejected until transition sections are implemented.
- EditableFloors mode generates the central pavement and sidewalk returns as native shape-edited Floors, with radial/surface split lines matching the design triangulation. Curbs remain closed DirectShapes. DirectShape mode generates all components as closed DirectShapes. Native top surfaces use the existing 3 mm sampled deviation check.
- Intersection definitions have their own versioned Extensible Storage schema, stable UUID, road references, anchor/stations, design settings and generated ownership/signatures. Road definitions retain the intersection trim ranges. Missing references/schema versions fail visibly.
- Applying a changed road propagates through all connected junctions. Junctions can share a cross section. The network rejects intersections whose pavement or roadside components still overlap in plan after fitting. Existing ground is preserved. Generation replaces the components owned by the affected roads and junctions.

## Current limits

- Two roads per junction, up to four arms. No automatic multi-road central plaza, roundabout, islands, slip lanes, markings, drainage or signal design.
- Straight horizontal approaches only; very acute approaches, excessive radius, insufficient road length and non-star-shaped/folded outlines are rejected with actionable messages.
- Sections must have centre-adjacent traffic lanes/shoulders, then an optional curb and optional sidewalk. No pavement elevation steps. Pavement thickness must match across the intersection; connected curb/sidewalk thicknesses must match. Green strips, gutters and daylight transitions at junctions need further section rules.
- The approach grades/crossfalls and a shared centre elevation determine the triangulated grading. Inspect slopes and surface breaks in preview; this is not automatic intersection drainage optimization.
- Terrain is hidden in the network preview; it is still sampled for corridor generation. Protected/manual geometry is not imported into the preview.
- The network regenerates the affected roads and junctions as a whole, rather than updating only a few individual faces. Very large connected networks need additional performance testing.
- Other unconnected roads/structures near the junction are not a complete collision-analysis input. Inspect such cases before applying. Independent native Floors can trigger Revit overlap warnings where crossings have no saved connection.
- CSV road exports cover trimmed ordinary corridors; an integrated network/junction quantity report is not yet exposed. Junction elements retain their own material/area/solid-volume metadata.

## Verification

Core tests cover T/Y/X topology, closed meshes, cuts without overlapping corridor spans, full 3D seam matching, reversed branch direction, world-coordinate precision, grade separation, invalid setbacks, missing/duplicate connections, connected-network propagation and persistence.

WPF tests open the junction editor, render a T preview and confirm its endpoint matching/cuts do not modify input road definitions. The opt-in `JunctionHostTestApp` tests actual native junction Floors, radius/setback changes, linked-road width changes, save/reopen, manual conflict/overwrite, connection removal/restoration, and original terrain/unrelated element preservation. Results are stored separately as `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\<year>\junction-result.txt`.
