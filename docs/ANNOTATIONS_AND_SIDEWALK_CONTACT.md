# Spot annotation updates and sidewalk contact — Revit 2027

## Sidewalk contact

For a straight sidewalk approaching a side with a curb but no sidewalk, the sidewalk keeps its full width and ends at the curb-return tangent. On a curved approach, or where the receiving curb is missing, a terminal sidewalk in a curb/sidewalk section follows its original outside offset until it meets the return. More complex ordered bands use their normal transitions.

For the clipped corner, the inner edge follows the generated curb's outside top edge. The outside edge continues the source sidewalk's offset along the source line/arc alignment. The intersection is solved on the actual sampled curb segment, so its terminal point is shared in space with the curb. The resulting patch is closed, with the configured material/thickness. Both-sided sidewalk returns keep their existing width/slope interpolation. Full-width carriageway slabs across the axis remain active.

## User spot elevations and coordinates

Regeneration can now snapshot and recreate dependent **Spot Elevation** and **Spot Coordinate** annotations on the replacement road/junction geometry, in the original owner view. The annotation's type, measured location, text/leader placement, shoulder, pin state and writable instance parameters are retained. Restored annotations receive new Revit element IDs and remain user annotations.

The source of the reported dependency error was two Target (Project) spot elevations in **Section 1**, attached to linear Floor references. A section spot cannot always use a model top-face reference. Restoration tries suitable model/view face and edge references at the measured point. If a native slab needs a linear anchor at that point, a surface point is inserted at the existing design elevation. Old top-face triangle centroids and solid volume are checked before accepting it. The representation signature/dependency records are refreshed, excluding user annotations, so the next regeneration does not treat this controlled anchor as a manual geometry change.

The entire replacement and annotation restoration stay inside the rollback group. A spot whose measured location is outside all replacement road surfaces rejects the update and restores the original road and annotations. Other dependent user objects still use the dependency guard. This is not a general migration service for every Revit annotation or constraint type.

## Manual acceptance

1. Save and restart Revit 2027 after installation.
2. Use native output for a road with sidewalks. In a section view, add Spot Elevations by selecting the sidewalk slab edges on both sides.
3. Regenerate the road and create/update a connected junction. Verify that both spots remain in their section and retain their type, leaders and formatting.
4. Change the design elevation and regenerate. Check the displayed elevations against the resulting slab. Repeat regeneration to check persistence of the reattached references.
5. For a branch without sidewalks, inspect the preview and model: check the full-width cap at a straight, curbed crossing and the original outside offset on a curved approach.
6. Save, close and reopen the RVT; regenerate once more. For the synthetic annotation fixture, moving a road away from a measured spot is expected to roll back safely.

## Tests and artifacts

Core tests check exact sidewalk/curb contact, the analytic straight-road contact location, continuation of a curved source sidewalk's outside offset, closed oriented solids and road/junction seams. WPF mixed preview tests use the same meshes. `SpotAnnotationHostTestApp` exercises native/DirectShape/native output, new junctions under existing annotations, profile changes, standalone regeneration, type/XY/leader/pin/prefix preservation, unrelated annotations and outside-road rollback. The copied user fixture separately covers the two real section annotations.

Host results and model copies are under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`. The runner never saves the original user RVT. Refer to VERIFICATION.md for the latest completed checks.
