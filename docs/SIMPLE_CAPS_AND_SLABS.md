# Simple sidewalk ends and unified pavement slabs — Revit 2027

**Later correction:** the straight sidewalk cap below has been superseded by contact with the crossing curb while continuing the original outside alignment offset. The unified-slab descriptions remain active. See [ANNOTATIONS_AND_SIDEWALK_CONTACT.md](ANNOTATIONS_AND_SIDEWALK_CONTACT.md).

## Sidewalk termination

When only one connected side has a sidewalk, it keeps its full width along its approach and ends with a straight cap at the corner-return tangent. It no longer narrows to a pointed wedge around the corner. Curbs continue along the designed radius when both sides have curbs. If a curb is absent, the existing curb transition remains supported.

When both sides have sidewalks, the return still connects their widths/slopes/elevations. The editor preview and Revit output use the same geometry. Existing saved junctions adopt this behavior on their next Apply; there is no automatic model change on opening the editor.

## One pavement element across the axis

Compatible center-adjacent left/right traffic lanes now form one closed carriageway mesh per station interval. Center-adjacent pedestrian paving can also be combined. Native mode attempts one shape-edited Floor for each such interval; DirectShape mode creates one closed-solid DirectShape. Curbs, outer sidewalks and shoulders remain separate components.

The common centerline side faces are canceled and shared vertices are welded. Original top/bottom design triangles, crown elevations, independent left/right cross slopes, surface area and volume are retained. The centerline remains an internal shape line where needed for the crown, rather than a boundary between two Revit elements. Plan outlines exclude it. Revit may still display shape/face edges when Show Edges is enabled.

Combining requires matching material, thickness and centerline elevation offset. Different materials/depths remain separate to preserve their properties. Generated records retain both source component IDs and a stable combined ID; width/profile edits do not change that ID. An old protected half is left separate, while preserving a combined component keeps the full-width body across its chunks. Existing manual-edit detection/replacement choices remain active.

Sampling chunks (normally 50 m) and junction trim ranges still determine the intervals. This does not turn the whole road network or the intersection and all approaches into one Floor. The central intersection remains its own patch. Native geometry that cannot match the design within tolerance still falls back to DirectShape with a reason in generation notes.

## Test in Revit

1. Save the RVT and restart Revit 2027 after installation.
2. Open an existing intersection in Road Manager → Intersections / branches, refresh the preview and Apply network to Revit. Inspect full-width sidewalk ends and the retained curb radius.
3. Select the carriageway in Revit: a compatible segment spans both sides of the axis as one element. Use EditableFloors for native slab tools.
4. Change a left/right width or cross slope and Apply. Check the crown and both outside edges.
5. Edit a native slab manually, then regenerate. Verify detection and Preserve/Replace behavior. Save/reopen and regenerate again.

## Verification

Core checks cover full-width body counts, closed consistent meshes, exact design top triangles on curved/vertical-curve alignments, volume/area continuity, independent slopes, material/thickness separation, stable IDs/protection, centerline-free plan outlines and straight full-width caps. WPF mixed previews are visually inspected. The opt-in mixed-road Revit suite additionally checks actual native body counts, manual elevation editing/Preserve/explicit width replacement and a corrected copy of the saved user fixture.

The geometry diagnostic formatter now explicitly formats vector coordinates, avoiding recursive record formatting when an error includes a point.
