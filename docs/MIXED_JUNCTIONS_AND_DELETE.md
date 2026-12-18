# Mixed road sections and Manager deletion — Revit 2027

## Connect different sections

Urban, Rural and Pedestrian roads can connect without requiring identical optional curbs/sidewalks. Existing junction settings and the explicit Apply workflow are retained.

Return bands interpolate width, elevation offset, cross slope and thickness when both connected sides include the component. An absent curb can taper to a closed tip. **Current sidewalk correction:** a missing adjoining sidewalk is handled by filling the pocket up to the actual curb intersection with the source sidewalk's outside offset. See [ANNOTATIONS_AND_SIDEWALK_CONTACT.md](ANNOTATIONS_AND_SIDEWALK_CONTACT.md). Compatible pavement halves combine across the axis as described in SIMPLE_CAPS_AND_SLABS.md.

Pedestrian paving next to the centerline is accepted as junction pavement. The central pavement uses the main road's material; approach materials outside the junction are retained, and differing pavement materials are reported in design notes. Returns use their first available side's material.

Both EditableFloors and DirectShape remain supported. A variable-thickness return uses DirectShape to preserve its actual underside, with an explicit generation note. Constant-thickness pavement/sidewalks still attempt native Floors. DirectShape plan outlines continue to omit internal triangulation.

Current limits: the central connected pavement components must share a thickness. Supported section order is pavement/shoulders (or centerline pedestrian paving), optional curb, optional outer sidewalk. Gutters/green strips and separate construction layers still need their own intersection treatment. Return radius, terrain reference, profile grading and self-intersection checks remain enforced.

## Delete a road whose geometry is missing

Deleting generated elements directly in Revit retains the saved road definition for recovery. Road Manager now reports **Geometry missing — definition retained**, **Partly missing**, or **Draft — no generated geometry**, based on actual model elements.

To permanently remove the definition, select it in Road Manager and use **Delete**. Its confirmation includes the number of affected intersections. The operation removes the selected road's remaining owned elements, its saved definition, its direct intersection patches and those intersection definitions in one rollback/undo group. It also works when all road geometry is already absent or a stale intersection refers to a nonexistent neighbor.

Surviving road geometry and other intersections are retained. Only trim references for the removed intersections are cleared; affected neighbors are marked **Needs update** with an explanatory note. Use **Regenerate** on those neighbors to close former junction gaps. Deletion deliberately does not regenerate neighbors automatically, so invalid/missing terrain or manual edits on a neighbor cannot trap the deleted road in Manager.

All deletions use the existing probe/rollback dependency check; unrelated user elements remain outside the deletion set. Save the RVT to persist removal.

## Terrain gaps discovered during verification

Additional junction stations can fall outside the available Toposolid surface even when an earlier road used fewer stations. Generation now records unavailable ground samples explicitly and continues using the independently defined design profile. Ground table cells are blank and the graph/cut-fill shading breaks across these gaps. No terrain elevations or earthworks are extrapolated. Warnings appear in the profile/preview and generation notes.

Initializing a new road from terrain remains strict. **From terrain** refuses a profile containing gaps and retains the existing design. Legacy ground samples default to available when loading old definitions.

## Checks

- Core tests cover all nine Urban/Rural/Pedestrian combinations, tapered curved approaches, exact top/bottom road seams, closed consistently oriented solids, outline-only plans, differing sidewalk thickness and ground-gap persistence.
- WPF checks cover mixed-section preview without source mutation and unavailable ground without design replacement.
- The opt-in `MixedRoadHostTestApp` tests both output modes, 3 m radius/5 m setback, native intersection pavement, full/partial model deletion followed by Manager deletion, retention of another junction and neighboring elements, surviving network regeneration, stale references, independent design over ground gaps, save/reopen, existing terrain and unrelated element preservation.
- Host files/results are in `%LOCALAPPDATA%\RevitRoadDesigner\HostTests\2027`. The saved user model is copied to a separate test input; the original project is never saved by the fixture runner.

## Manual acceptance

1. Save and restart Revit 2027 after installation.
2. Connect an Urban road to a Rural road, set radius 3 m and setback 5 m, refresh preview, then Apply. Inspect sidewalk pockets meeting the curved curb and the curb transitions in both output modes.
3. Delete one branch's generated elements in Revit. Reopen Road Manager and check the missing/partial status.
4. Select that branch and Delete. Confirm the connection count. Verify its row and associated patch disappear, while the other road remains.
5. Regenerate the neighbor marked Needs update. Save, close and reopen; verify the deleted road/connection do not return.
