# Revit Road Designer roadmap

## Phase 1 — functional MVP

Deliver line/arc alignment ordering and validation, metric stationing, non-destructive Toposolid sampling, independently persisted vertical profile, interactive profile and typical-section editors, closed component solids, transactional regeneration, and road management. Compile against each locally installed API. Automated core tests and an in-Revit verification procedure are release gates. Host validation must be reported separately from compilation.

Update 02 adds the section-edit crash correction, snapped point drawing with radius fillets, an independent named section library, explicit vertical-curve tools, WPF Plan/3D preview, editable native Floor output for lanes/sidewalks, and manual-edit protection. See UPDATE_02.md for behavior, limitations and acceptance steps.

## Phase 2 — construction

Expand component/layer editing, daylight intersection and earthworks, material selection, vertical-curve tools, geometric robustness and verified quantities. Core primitives may exist earlier without claiming the complete workflow.

## Phase 3 — documentation and proposed terrain

Evaluate supported Toposolid operations on a separate proposed terrain; never alter existing terrain implicitly. Add profile/section drafting, schedules, earthworks documentation and richer exports. Reject unsupported operations with explicit messages.

## Phase 4 — deferred

Variable sections, superelevation, roundabouts, markings, drainage networks, furniture, lighting and IFC remain deferred. Following the explicit user request after the MVP, Update 03 implements T/Y/X intersections and branches between two roads with straight approaches, independently of those other advanced features. See JUNCTIONS.md.

Current active development target is Revit 2027 only, as requested. Revit 2026 configurations remain in source but are no longer part of the active release/test work.

## Runtime decision

Local RevitAPI.runtimeconfig.json: Revit 2026 targets net8.0; Revit 2027 targets net10.0. A net8-only host assembly cannot reference the installed 2027 API. Core remains net8.0; WPF and adapter select the matching runtime by build configuration. No paid dependencies or cloud processing.

## Restored native output

Revit 2027 again supports editable Floors for pavement/sidewalks, including intersection patches, with per-component DirectShape fallback. Both road and junction-network editors expose the output selector. Existing DirectShape plan cleanup remains intact. See DUAL_OUTPUT.md for verification, manual-edit protection and 3D edge-display limits.

## Mixed sections and road lifecycle correction

Optional curb/sidewalk returns now taper between different Urban/Rural/Pedestrian sections. Manager detects missing/partial geometry and can remove a road with its associated junctions without rebuilding invalid neighbors. Remaining roads are marked for regeneration. Unavailable ground samples are explicit gaps; independent design geometry can still generate. Core/WPF and real Revit 2027 checks include the copied user screenshot fixture. See MIXED_JUNCTIONS_AND_DELETE.md.

## Simplified ends and full-width pavement

The subsequent sidewalk correction uses straight full-width caps at corner tangents when the adjoining road has no sidewalk. Compatible left/right center-adjacent pavement is combined across the axis into one body per interval, retaining its crown, design triangles and edit protection. See SIMPLE_CAPS_AND_SLABS.md.

## Spot annotations and actual sidewalk contact

The later sidewalk correction fills the corner pocket up to the actual crossing curb, while retaining the original outside sidewalk offset. Regeneration preserves supported spot elevations/coordinates, including section-view Floor edge references through checked on-surface anchors. Representation signatures are updated so controlled anchors do not trigger false manual edits. See ANNOTATIONS_AND_SIDEWALK_CONTACT.md for the current workflow.
