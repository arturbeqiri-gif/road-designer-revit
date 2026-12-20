# Spot annotation updates and sidewalk contact — Revit 2027

## Sidewalk contact

At a missing-sidewalk connection, the sidewalk ends on the sampled rounded return, using the requested curb radius and the gutter boundary. Its curb follows the complete sidewalk boundary with a fixed section width, vertical rise and thickness. The sidewalk outside rail keeps its source alignment offset. The curb back shares every sidewalk cap vertex; its front uses a constant perpendicular offset with mitered sampled joints. The cap rise follows the gutter with the configured curb step. The cut cap retains the intermediate arc vertices; the gutter meets the road-facing curb edge at the lower curb elevation. Its inner rail and the adjoining pavement boundary follow the adjusted return, preserving a shared boundary without placing the gutter beneath the curb. Matching outer bands still connect around the return.

Pavement, curb and sidewalk rails use a cubic elevation transition over the complete approach and return. Each rail meets the saved section at its own elevation and longitudinal grade. The outside sidewalk elevation begins changing before the radius tangent. Automatic approach fitting reserves at least 3 m, or the return radius if larger, before the tangent. When automatic fitting is disabled, insufficient transition space produces an approach-distance error.

The same junction plan supplies the preview and the Revit elements. Apply the network to regenerate existing geometry.

## User spot elevations and coordinates

Regeneration can now snapshot and recreate dependent **Spot Elevation** and **Spot Coordinate** annotations on the replacement road/junction geometry, in the original owner view. The annotation's type, measured location, text/leader placement, shoulder, pin state and writable instance parameters are retained. Restored annotations receive new Revit element IDs and remain user annotations.

The source of the reported dependency error was two Target (Project) spot elevations in **Section 1**, attached to linear Floor references. A section spot cannot always use a model top-face reference. Restoration tries suitable model/view face and edge references at the measured point. If a native slab needs a linear anchor at that point, a surface point is inserted at the existing design elevation. Old top-face triangle centroids and solid volume are checked before accepting it. The representation signature/dependency records are refreshed, excluding user annotations, so the next regeneration does not treat this controlled anchor as a manual geometry change.

The entire replacement and annotation restoration stay inside the rollback group. A spot whose measured location is outside all replacement road surfaces rejects the update and restores the original road and annotations. Other dependent user objects still use the dependency guard. This is not a general migration service for every Revit annotation or constraint type.

## Manual acceptance

1. Save and restart Revit 2027 after installation.
2. Use native output for a road with sidewalks. In a section view, add Spot Elevations by selecting the sidewalk slab edges on both sides.
3. Regenerate the road and create/update a connected junction. Verify that both spots remain in their section and retain their type, leaders and formatting.
4. Change the design elevation and regenerate. Check the displayed elevations against the resulting slab. Repeat regeneration to check persistence of the reattached references.
5. For a branch without sidewalks, inspect the preview and model: check the full-width end against the receiving edge and the original outside offset on a curved approach.
6. Save, close and reopen the RVT; regenerate once more. For the synthetic annotation fixture, moving a road away from a measured spot is expected to roll back safely.

## Tests and artifacts

Core tests check exact sidewalk/curb contact, the analytic straight-road contact location, continuation of a curved source sidewalk's outside offset, closed oriented solids and road/junction seams. WPF mixed preview tests use the same meshes. `SpotAnnotationHostTestApp` exercises native/DirectShape/native output, new junctions under existing annotations, profile changes, standalone regeneration, type/XY/leader/pin/prefix preservation, unrelated annotations and outside-road rollback. The copied user fixture separately covers the two real section annotations.

Host results and model copies are under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`. The runner never saves the original user RVT. Refer to VERIFICATION.md for the latest completed checks.
