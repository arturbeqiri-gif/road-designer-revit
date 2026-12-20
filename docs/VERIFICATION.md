# Verification — 2026-12-17

Installed local APIs: Revit 2026 and Revit 2027. SDK: .NET 10.0.403. Runtime configuration files identify net8.0 and net10.0 respectively.

- `dotnet build RevitRoadDesigner.sln -c Revit2026`: PASS, 0 warnings, 0 errors.
- `dotnet build RevitRoadDesigner.sln -c Revit2027`: PASS, 0 warnings, 0 errors.
- Core executable suite: PASS, 21 tests, 0 failures.
- Revit 2026 host fixture: PASS — actual closed Revit solids, parameter update, owned geometry replacement, unrelated element preserved, original Toposolid volume unchanged, RVT save/close/reopen, regeneration after reopening.
- Revit 2027.4 host fixture: PASS — same checks.

Host fixture results and editable RVT models are at `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2026` and `2027`. Temporary host-test manifests were removed after execution. Test add-in binaries remain under tests/bin and are not installed by the production installer.

These host checks validate geometry/persistence in the real APIs. Full interactive visual acceptance of all editor actions has **not** been completed. Follow MANUAL_TEST.md before production use. Remaining scope and limitations are documented in IMPLEMENTATION.md.

## Update 02 — current verification

- Complete solution builds: Revit2026 and Revit2027 configurations, zero warnings/errors.
- Core suite: 27 passed, 0 failed. Added picked-axis fillets, right turns, radius rejection, three-point arcs and protection/output persistence.
- WPF suite: 8 passed, 0 failed on each runtime. Reproduces active row editing during preview refresh; verifies profile rows stay intact, named section snapshots are independent, preview does not mutate the input definition, invalid inputs stay in the editor, section/3D rendering, and independent library editing.
- Real Revit 2027 testing has exercised native Floor creation on the curved, graded road. It exposed a compound-structure EndCap issue (corrected by preserving the template structure), expected Toposolid/Floor overlap warnings (now narrowly handled and recorded), and native Floor auxiliary elements created on commit (now registered for safe replacement).
- **Final updated host test is pending manual approval of the Revit unsigned-add-in startup dialog.** Previous full PASS entries above apply to the original DirectShape baseline, not to all Update 02 features. Do not report native Floor preservation/save-reopen acceptance as complete until the current `HostTests/<year>/result.txt` reports PASS.

Subsequent host results now report PASS for Update 02 on both versions: native Floors, manual edit detection/preservation and protection/signatures after save/reopen. The earlier pending note above records the state during that work, rather than the final outcome.

The pending test instances use the separate HostTestApp fixture. They create only their own test documents. Temporary `RoadDesignerHostTest.addin` manifests should be removed once verification completes. Existing user project windows are not test targets. Exact new behavior and remaining limits: UPDATE_02.md.

## Update 03 — intersections and branches (Revit 2027)

- Core suite: 43 passed, 0 failed, including T/Y/X topology, closed junction meshes, fully matching 3D cut seams, corridor trimming, network propagation, analytic candidate finding, invalid geometry and world-coordinate handling.
- WPF suite adds an actual T-junction editor/preview test which confirms input road definitions remain unchanged.
- Actual Revit 2027.4 junction host result: PASS. Tests native Floor T/X/Y intersections, rounded curb/sidewalk returns, radius/setback changes, save/reopen, regeneration after linked-road width changes, manual-edit conflicts and explicit overwrite, connection removal/corridor restoration, and original terrain/unrelated element preservation.
- The editable fixture models and result are under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`: `RoadDesigner-junction-test.rvt`, `RoadDesigner-junction-X.rvt`, `RoadDesigner-junction-Y.rvt`, and `junction-result.txt`.
- User requested Revit 2027 only during Update 03. The 2026 test session was stopped; it is not a required release check for this update.

Automated fixture generation does not replace interactive testing of every picking/snap/drag gesture. Native API calls used by the new patch generator are the already compiled/host-tested Floor, SlabShapeEditor, Extensible Storage and transaction APIs. See JUNCTIONS.md for geometric scope and limitations.

## Curved intersection / blank preview correction

- Screenshot showed the straight-only approach rejection, followed by an empty preview. The return solver now evaluates actual circular/linear alignment offsets and uses exact approach tangents at cut stations.
- Core: 48 tests passed, including automatic approach fitting, curved trunk/short branch overrun, curved 3D seam/manifold checks, valid default distances and concave polygon triangulation.
- WPF: 10 tests passed, including the screenshot-style curved junction at 3 m requested distance/6 m radius, context retained with invalid settings and successful Refresh recovery.
- Actual Revit 2027 curved host fixture: PASS — editable Floors, curved curb/sidewalk returns, automatic fitting, branch overrun, save/reopen/regenerate. Result/model: `HostTests/2027/curved-result.txt` and `RoadDesigner-curved-junction.rvt` under LocalAppData/RevitRoadDesigner.
- A copy of the user's last-saved RVT was opened only in a separate test instance. Its saved state contained zero road definitions; the original/open user document was not changed. Therefore the fixture reproduces the screenshot geometry pattern, rather than claiming to have tested the exact unsaved in-memory definitions.

## DirectShape-only change

At the user's request, the native Floor backend and output selector have been removed from production source. All generated road/junction components now use DirectShape. Legacy native road elements are migrated by the stored design; unrelated native Floors remain outside the replacement set.

- Revit2027 solution build: zero warnings/errors.
- Core suite: 48 passed.
- WPF suite: 11 passed, including legacy-input normalization and absence of a native Floor selector.
- Source scan: no Floor.Create / SlabShapeEditor / EditableFloorBuilder in production code.
- Fresh actual Revit 2027 runtime results: PASS for migration with missing helper registrations/unrelated Floor preservation, DirectShape-only T/X/Y generation/update/persistence/manual-move detection, and the curved-approach fixture. Results: `directshape-result.txt`, `junction-result.txt`, and `curved-result.txt` in the 2027 HostTests directory.
- The current saved user fixture now contains the roads. Applying the screenshot-style connection to a copy of that fixture also passed. Corrected copy: `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027\RoadDesigner-screenshot-fixed-copy.rvt`. The original/open user document was not saved or changed by these tests.

The migration test deliberately clears old auxiliary registrations and preserves an unrelated native Floor. A separate copied user RVT is included in the curved fixture when available; the original/open RVT is not changed by the test runner. See DIRECTSHAPE.md for current behavior; earlier native Floor verification entries are historical.

## Clean plan graphics

- Revit2027 solution build: zero warnings/errors.
- Core suite: 50 passed, including suppression of station/triangle interior edges from strip and junction outlines.
- Actual Revit 2027 plan host: PASS on 16 road/intersection DirectShapes from the corrected user-fixture copy. Default 3D solid signatures, volumes, element IDs and road definitions remained unchanged. Plan representations persisted through save/reopen and reapplied successfully.
- Exported before/after Site-view PNGs were visually inspected. Dense road triangle/station edges are removed; outer/component boundaries, axis lines and unrelated terrain lines remain.
- Result and artifact: `HostTests/2027/plan-result.txt`, `RoadDesigner-clean-plan.rvt`, `plan-before - Floor Plan - Site.png`, `plan-after - Floor Plan - Site.png` under LocalAppData/RevitRoadDesigner.
- This is a plan representation change. Hidden-line/wireframe 3D edges are not suppressed. See PLAN_GRAPHICS.md.

## Native Floors restored alongside DirectShape

This supersedes the historical DirectShape-only release above. Both modes are active; existing saved modes are preserved. New ribbon-created roads default to EditableFloors. Road and junction editors expose output selection; the junction selector changes the connected network when explicitly applied.

- Revit2027 solution build: zero warnings/errors; Core 50 passed; WPF 12 passed, including both road output modes and junction output choice without source mutation.
- Actual Revit 2027 dual-output host: PASS on the corrected curved user-fixture copy. 7 native Floors and 9 DirectShapes, including native intersection pavement; no native fallback in this fixture.
- Verified native Floor manual elevation edit detection, unchanged model after default conflict rejection and successful explicit overwrite. Verified DirectShape-to-Floor-to-DirectShape conversion, persistence/reopen/native regeneration and unchanged terrain volume.
- Plan cleanup still leaves default DirectShape signatures unchanged. The production installer DLL hashes match the compiled Revit/UI/Core binaries.
- Native and DirectShape comparison PNGs were inspected with ShadingWithEdges enabled. Native shape-editor split lines can remain visible in 3D; choose a presentation without Show Edges for an edge-free view. No existing user view was changed by the test.
- Test source: `DualOutputHostTestApp.cs`; runtime result: `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027\dual-output-result.txt`. Separate saved copies: `RoadDesigner-native-output.rvt`, `RoadDesigner-dual-output-directshape.rvt`. The original/open user RVT was not saved or modified.

See [DUAL_OUTPUT.md](DUAL_OUTPUT.md) for usage, fallback and manual-edit limits.

## Mixed sections, missing geometry and deletion correction

- Revit2027 solution: zero warnings/errors; Core **62 passed**, WPF **14 passed**. The added geometry checks cover all nine preset pairs, curved mixed approaches, exact top/bottom seams, closed consistently oriented meshes, tapered plan outlines, variable sidewalk thickness and available/missing ground persistence. UI checks confirm mixed preview and ground gaps do not change the source road/design.
- Actual Revit 2027 `MixedRoadHostTestApp`: **PASS** for both DirectShape and EditableFloors. Urban/Rural and Urban/Pedestrian connections use radius 3 m/setback 5 m, with native intersection pavement in native mode. Full and partial model deletions are detected; Manager service removes road/associated junction definitions and patches while retaining neighboring elements and another junction. Survivors regenerate; stale connections with missing road references can be removed; deletion persists after reopen. Terrain volume and an unrelated element remain unchanged.
- Explicit design geometry can generate over unavailable ground samples, with flags/notes rather than fabricated elevations. New-road terrain initialization stays strict. The profile graph/table and cut/fill display leave gaps; From terrain preserves the design when ground is incomplete.
- The actual saved user file was copied to a separate fixture. Manager-style cleanup of missing generated roads followed by Road 03 / Road 01 branch connection at the screenshot's 3 m radius/5 m setback: **PASS**. Additional ground samples uncovered unavailable Toposolid regions; these are now stored/reported as ground-profile gaps while the independent design generates correctly.
- Results: `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027\mixed-road-result.txt` and `mixed-user-result.txt`. Corrected model copy: `RoadDesigner-mixed-user-fixed.rvt`. The original user RVT was not modified or saved by the fixture runner. The WPF mixed-preview PNG was visually inspected.

See [MIXED_JUNCTIONS_AND_DELETE.md](MIXED_JUNCTIONS_AND_DELETE.md) for the exact workflow and retained limitations, including matching central pavement thickness.

## Straight sidewalk caps and full-width slabs

- Revit2027 solution build: zero warnings/errors. Core **70 passed**, WPF **14 passed**. The Release Core suite was built/run in `artifacts/core-joined-a` because a terminated earlier test process still held the default output copy. A recursive vector record diagnostic formatter exposed by an intentional seam failure was corrected and is now covered by a formatting regression test.
- Core adds checks for one body per full-width interval, independent left/right slopes, unchanged design triangles/volumes on horizontal and vertical curves, closed oriented surfaces, no internal axis wall/plan edge, matching-property rules, stable IDs/protection, and constant-width straight sidewalk ends at the corner tangents.
- Actual Revit 2027 mixed-road host: **PASS** in DirectShape and EditableFloors modes, including one full-width native pavement/pedestrian Floor per expected interval. Manual native elevation edits, Preserve without overlapping/replacing joined chunks, explicit width replacement, missing/partial model deletion, network cleanup, terrain/unrelated elements and save/reopen checks passed.
- Copied saved screenshot fixture: **PASS** with straight sidewalk caps and unified native carriageway output at radius 3 m/setback 5 m. Native 3D PNG was visually inspected with Shading (edges off). Existing user views were not altered; the comparison view exists only in the test copy.
- Artifacts under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`: `mixed-road-result.txt`, `mixed-user-result.txt`, `RoadDesigner-simple-caps-unified.rvt`, and `simple-caps-unified - 3D View - Simple sidewalk caps and unified road slabs.png`.

See [SIMPLE_CAPS_AND_SLABS.md](SIMPLE_CAPS_AND_SLABS.md) for usage and native/compatibility limits. This supersedes the earlier missing-sidewalk taper description; curb-only transitions and two-sided sidewalk returns remain available.

## Section spot annotations and actual sidewalk contact

- Revit2027 build: zero warnings/errors. Core **71 passed**, WPF **14 passed**. The Core Release executable ran from `artifacts/core-corner-contact`. Tests now require exact curb contact, the analytic corner intersection and continuation of the source outer offset on curved alignments. The former straight-cap assertion was replaced by the corrected contact requirement.
- Real Revit spot suite: **PASS** for new junctions under existing spot elevations/coordinates, network and standalone regeneration, profile elevation changes, native/DirectShape/native conversion, type/measured XY/leader/pin/prefix retention, unrelated spot preservation, no road ownership of user annotations, outside-road rollback and save/reopen. Result: `spot-result.txt`.
- Copied actual user fixture: **PASS**, including its two Target (Project) spot elevations (original IDs 362503/362507) in Section 1 (view 362493), attached to Floor linear references. The network was applied, regenerated again, saved, reopened and regenerated once more. Both annotations remained in their view at their measured XY with their original type; controlled section anchors did not trigger false manual-edit conflicts. Result: `mixed-user-result.txt`.
- The mixed-road native/DirectShape suite also passed with corrected corner pockets, full-width pavement bodies, manual edit preservation/replacement, deletion/network recovery and terrain/unrelated-element preservation. Result: `mixed-road-result.txt`.
- Section-edge restoration uses checked on-surface points only when a compatible existing reference is unavailable. The old slab top triangle centroids remain within 3 mm and solid volume within 1 ppm (plus numerical tolerance); representation signatures and native helper records are refreshed. User annotations remain excluded from generated auxiliary/dependent ownership records.
- The actual model's 3D export was visually inspected: the two missing sidewalk pockets are filled to the curved curb and the original outside sidewalk edge continues to contact. DirectShape plan cleanup and unified carriageway output remain active.
- Artifacts under `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`: `RoadDesigner-sidewalk-contact.rvt`, `sidewalk-contact-unified - 3D View - Sidewalk contact and unified road slabs.png`, `RoadDesigner-spot-annotations.rvt`. The source user RVT was copied for testing and was not saved by the runner.

See [ANNOTATIONS_AND_SIDEWALK_CONTACT.md](ANNOTATIONS_AND_SIDEWALK_CONTACT.md) for current behavior. This supersedes the historical straight sidewalk cap. Other unsupported dependent annotation/constraint types retain rollback protection; this is not a general rehosting API for every Revit annotation.

## Curved steep branch grading — 2026-12-19

The saved reproduction uses Road 01 / Road 03, stations 101.560 / 37.984 m, radius 3 m and approach 10 m. The former triangulation rejected the junction above 25%. Interior diagonal changes and boundary-derived grading reduce the peak to 27.6209467%. This remains a steep design and the editor displays its warning while allowing Apply.

Core 81/81 and WPF 19/19 passed. The regression checks closed solids, all approach seam vertices, actual slope reporting and an enabled Apply action with a visible warning. Actual Revit 2027.4 (27.4.0.31) generated and saved the junction on a separate copy of the model. Result is under LocalAppData/RevitRoadDesigner/HostTests/2027/slope-fixed-20261219T200408/input.txt. The original user model was not edited by the host test.

## Rounded band ends and approach grading — 2026-12-19

Missing curb/sidewalk bands now end on the rounded return, retaining the original outside alignment offsets and all sampled arc vertices. Gutters continue through the return. Matching pavement, curb and sidewalk elevation rails use cubic grading over the full approach with saved endpoint grades. Automatic fitting reserves at least 3 m or one radius before the tangent. The uninterrupted opposite side of the same road retains its original grading.

Core 83/83 and WPF 20/20 passed, including rounded-cap shape, manifold solids, exact approach seams, gutter continuity, width changes and an outside sidewalk rail that starts changing elevation before the arc with the source approach grade. The saved Road 01/Road 02 fixture at radius 3 m and requested 5 m distance also checks against triangulation slivers.

Actual Revit 2027.4 (27.4.0.31) generated and saved both Road 01/Road 02 and Road 01/Road 03 intersections on a separate copy. Road 02 used fitted approaches 7.75 / 9.25 / 7.75 m with peak pavement slope 14.6062%. Road 03 retained a steep-surface warning at 26.7529%. Runtime result and model are under LocalAppData/RevitRoadDesigner/HostTests/2027/arc-caps-final-20261219T233107/input.txt and input.rvt.

## Fixed-section curb at sidewalk caps — 2026-12-20

The curb now follows the sidewalk's entire rounded cap. Its back rail shares the sidewalk boundary, while its front rail offsets that boundary by the configured width. The gutter's graded top surface supplies the curb rise along the cap. Solid thickness is fixed. Approach seam vertices still match the original curb and sidewalk sections.

Core 84/84 and WPF 20/20 passed. A dedicated test checks perpendicular width 0.15 m, rise 0.15 m above the gutter, vertical thickness 0.30 m, shared sidewalk vertices and closed consistently oriented solids. These dimensions come from the test section; production uses the stored component values.
Actual Revit 2027.4 also generated and saved both Road 01/Road 02 and Road 01/Road 03 connections on a separate saved-model copy. Result and RVT are under LocalAppData/RevitRoadDesigner/HostTests/2027/fixed-curb-20261219T235938/input.txt and input.rvt.

## Gutter contact at the fixed-section curb — 2026-12-20

The gutter outside edge now shares the curb front rail at the lower curb elevation. Its inside rail and the intersection pavement outline are regenerated together. The original gutter width transition and approach seam positions are retained. Curve sampling includes all curb-front breakpoints to avoid overlaps between separately tessellated edges.

Core 84/84 and WPF 20/20 passed. The curb regression checks every gutter/curb contact vertex, the 0.15 m rise and triangle footprint intersection area, in addition to fixed curb width/thickness and exact approach seams. Actual Revit 2027.4 generated both saved-model connections and Boolean solid intersections reported zero gutter/rounded-curb overlap volume. Runtime report and RVT are under LocalAppData/RevitRoadDesigner/HostTests/2027/gutter-contact-20261220T010632/input.txt and input.rvt.
