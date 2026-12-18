# Update 02 — drawing, stable editing, previews and editable Floors

**Historical release notes.** Native Floor creation was subsequently removed at the user's request. All current output uses DirectShape; see DIRECTSHAPE.md. Curve/preview improvements supersede the original straight-only intersection restrictions; see JUNCTIONS.md.

## Workflow

Restart Revit after installing this build. Previously open Revit instances retain their already loaded DLLs.

### Draw or pick the alignment

Create Road → select existing terrain → choose **Draw axis by points** or **Pick existing lines / arcs**.

Drawing runs in a plan view with Revit snaps. Enter a horizontal curve radius, then pick the chain of tangent-intersection points. Temporary Model Lines show the picked segments. Esc finishes after at least two distinct points; with fewer points it cancels. Tangent circular fillets are calculated at direction changes. If a radius does not fit the picked segment lengths, creation stops with an explicit error. Temporary lines and drawing-plane changes are rolled back on both completion and cancellation.

Pick mode accepts connected Model Lines or Detail Lines, including circular arcs. Existing curved alignments must be tangent at joins. The Alignment tab can draw/pick a replacement axis; profile stations and vertical curve lengths scale by the new/old alignment length, while elevations are retained. Existing terrain is then resampled. This is an explicit replacement, not automatic tracking of source-line edits.

### Reusable sections

Edit Section → **Create / edit reusable sections** works without an existing road definition in an open project. Start from a preset, edit components, enter a name and **Save section to library**. The library is local: `%LOCALAPPDATA%\RevitRoadDesigner\Sections`. Presets are versioned JSON, written through a temporary file and atomic replacement.

In a road editor, choose a library item and **Use selected section**. This copies the section into that road. Saving or replacing a library preset does not change any other road. Mirror/reorder/add/remove operate on the road's own copy. Saving under the same name replaces that library preset.

**Import section JSON** accepts both new library presets and legacy plain-section JSON files saved by the first build. Importing changes only the draft; Save section to library stores the imported section for reuse.

### Vertical curves

Select an interior PVI in the graph or table → **Add / edit vertical curve** → enter its length in metres. These are symmetric parabolic vertical curves, tangent to adjacent grades. Length 0 removes a curve. **Smooth all PVIs** assigns lengths up to 20 m, bounded by adjacent station spacing. Exact stations, elevations, outgoing grades and curve lengths remain available in the table. Invalid overlaps are reported without accepting the curve.

### Preview, then apply

**Plan / 3D preview** shows the calculated corridor and a snapshot of the existing terrain. Left drag orbits; right/middle drag pans; wheel zooms. Plan, 3D and Fit road change the camera. All preview geometry uses WPF, with no Revit element creation.

**Save definition** persists the road draft only. **Apply to Revit** creates/replaces geometry. Cancel discards the editor draft. Temporary axis drawing is the exception: its preview lines exist briefly in Revit and are rolled back when drawing ends. The editor remains modal, so it does not call Revit from background threads or modeless callbacks.

### Editable Floors and manual edits

Alignment & output → **EditableFloors** generates each traffic lane and sidewalk chunk as a native, single-layer shape-edited Floor. Curbs and other components remain DirectShapes. **DirectShape** mode remains available for all components. Existing definitions retain their previous DirectShape mode; new roads default to EditableFloors.

The Floor generator creates horizontal boundaries, sets thickness/material types, changes shape vertices and adds split lines consistent with the design triangulation. It checks the resulting top surface at design-triangle centroids; deviations over 3 mm fail the entire generation. This is a sampled geometric check, not a proof of exact curved-surface equality. No silent fallback changes the chosen output mode.

Expected Floor/Toposolid-overlap warnings are acknowledged only when every referenced Floor belongs to this road and the other element is exactly the selected existing terrain. A count is recorded in Road Manager's Generation notes. Other warnings/errors are not suppressed; the existing terrain is not cut or modified.

Before an update, canonical actual-geometry signatures detect manual contour/elevation/type/material changes to generated components. The choice is:

- **Preserve manual edits:** freezes the whole affected component, including all its chunks. Other components regenerate. Protection persists in the RVT.
- **Replace manual edits:** explicitly discards detected edits and reconstructs those unprotected components.
- **Cancel:** leaves geometry and stored definition unchanged.

The Alignment tab can clear component protection. The following Apply asks again if the original manual changes still exist. A protected component's design preview may differ from its actual Revit geometry; inspect manual changes in Revit. Manual geometry is not reverse-engineered into road parameters. CSV still reports the design mesh, rather than preserved manual geometry.

Generated Floors register the auxiliary elements Revit created with them. Replacement permits those original auxiliaries, but refuses unexpected dependent deletions, such as annotations added later, and rolls back. This avoids silently deleting user-created dependencies. The broader explicit **Delete road** action continues to delete the chosen road and its dependents after confirmation.

## Stability correction

The original crash was reproduced from the Revit journal: `Refresh is not allowed during an AddNew or EditItem transaction`. Table edit callbacks now schedule only status/graph/preview updates. They do not call Items.Refresh, replace ItemsSource or commit another grid while a row is editing. Structural changes, library assignment and undo/redo explicitly finish both cell and row edits first. Editor timers stop on closing, and editor-owned event callbacks handle invalid input locally.

## Limits

- Drawing currently provides picked straight segments with automatic radius fillets. It does not embed Revit's full native Line/Arc sketch palette.
- Shape-edited Floors have sampled planar faces. Difficult configurations may require DirectShape mode, reported explicitly. Single-layer slab types provide editable native output; full multi-layer road construction remains a later feature.
- The viewer runs inside Revit's process; it does not provide process-level crash isolation. Large terrain displays are subsampled above 25,000 triangles, which can leave display gaps. Sampling for road calculations continues to use all terrain top triangles.
- Frozen components do not follow later profile/width changes. Their preview and design-mesh quantities intentionally remain labelled as design values.
- Section library is local to this Windows user; road section snapshots persist in each Revit document.
- Missing/deleted generated elements are recreated unless their component is protected. Geometry signatures do not treat comment/name-only changes as manual shape edits.
