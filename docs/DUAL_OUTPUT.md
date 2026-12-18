# Floors and DirectShape — Revit 2027

Both output modes are available again. Opening an existing road preserves its saved mode. New roads created from the ribbon default to **EditableFloors**; a drawn branch inherits its main road's mode. Geometry changes still require an explicit Apply.

## Choose the output

- One road: open its editor, select **Alignment & output → Geometry output → EditableFloors**, then **Apply to Revit**. A connected road update also regenerates its junctions; junction pavement follows the main road's mode.
- A connected network: **Road Manager → Intersections / branches**, select the saved intersection, choose **Geometry output for connected network → EditableFloors**, then **Apply network to Revit**. This explicitly sets the mode for all roads in that connected network.
- Choose **DirectShape** in the same selector to convert back. Changing a selector or using the preview does not change Revit geometry.

EditableFloors creates native Floors for the carriageway, curbs, sidewalks, gutters, planting strips and constant-thickness intersection returns. The floor builder checks triangle centroids within 3 mm. It can retry with Revit triangulation or divide a rejected road interval into smaller editable slabs. Excavations run after slab creation. Failed groups retry in reverse order and then in smaller groups. Any remaining uncut intervals are reported separately. Unsupported slabs report an error instead of converting pavement to DirectShape. Paint and terrain fill are separate DirectShapes. Variable-thickness junction returns require compatible thicknesses for Floor output.

Compatible center-adjacent pavement halves combine into one full-width body per interval, retaining the crown and independent cross slopes. Missing adjoining sidewalks now meet the curved curb at the original outside alignment offset. Dependent spot elevations/coordinates are handled during replacement. [Current details](ANNOTATIONS_AND_SIDEWALK_CONTACT.md).

## Appearance and manual edits

The DirectShape backend retains its outline-only Plan representation. **Clean road plan** remains available and does not change default 3D solids. Native Floors do not receive this separate DirectShape representation.

Shape-edited Floors can also show triangulation/split edges in 3D with Show Edges enabled. Restoring Floors gives native Revit edit tools; it does not guarantee edge-free 3D views. For a smooth presentation, use Shaded/Consistent Colors with Show Edges disabled in the view's Graphic Display Options. The add-in does not change presentation settings in existing views.

Manual Floor geometry/type/material changes are detected on later native-mode updates. The existing conflict workflow applies: preserve/replace/cancel for a standalone road. Connected networks require clearing protection and explicitly choosing replacement before retrimming edited components. Manual edits are not reverse-engineered into the alignment/profile/section definition. Explicitly converting a native road to DirectShape regenerates from that stored design and clears legacy Floor protection; review native edits before converting.

## Safety and persistence

Only owned road/junction geometry is replaced. Deletion is probed and rolled back first; unrelated dependents reject the update. Component attempts, road transactions and the network transaction group retain rollback protection. Existing Toposolids are preserved. Modes and road/junction definitions persist in the RVT.

The native floor type cache checks thickness and material before reuse. If an existing generated type was edited, a matching/new type is used rather than overwriting that type.

## Verification

- Revit2027 solution build: zero warnings/errors; Core 50 tests, WPF 12 tests passed.
- Actual Revit 2027 test on a copy of the corrected curved user fixture: 7 native Floors and 9 DirectShapes, including native intersection pavement, without fallback.
- Tested DirectShape → Floors → DirectShape, saved/reopened native-mode regeneration, unchanged terrain and unchanged default DirectShape signatures during plan cleanup.
- Manually changing a native Floor elevation is tested for detection, non-destructive default rejection and explicit overwrite.
- Comparison PNGs were inspected with ShadingWithEdges enabled. They confirm native output and the remaining split-edge visibility; they are not an edge-free appearance claim.

Test source: `tests/RoadDesigner.Revit.Tests/DualOutputHostTestApp.cs`. Result/copies are in `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`: `dual-output-result.txt`, `RoadDesigner-native-output.rvt`, `RoadDesigner-dual-output-directshape.rvt`. Tests never save the user's original/open project. Restart Revit after installation to load the new binaries.
