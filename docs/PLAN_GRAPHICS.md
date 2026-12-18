# Clean DirectShape plan graphics

The road solids use triangulated faces. Drawing every solid edge in a plan or wireframe view produced the dense station lines and triangle fans visible in the screenshot.

New road/intersection components now receive a separate **DirectShape Plan representation** containing only the boundary of the top surface. Interior triangle edges and sampling cross-edges are omitted. The model representation remains the original closed solid, retaining its materials, volume and 3D geometry.

For already generated components, use **Road Manager → Clean road plan**. This updates only road/intersection DirectShapes owned by saved Road Designer definitions. It does not delete/regenerate elements or change their IDs, road parameters or unrelated terrain/model graphics. The helper derives the top outline from the actual solid, so it does not substitute a stale parametric preview for moved model geometry.

Only plan graphics are replaced. True component boundaries and chunk ends can remain visible; lines belonging to terrain, Model Lines or other elements are outside this operation. Hidden-line/wireframe 3D views still show the solid's geometric edges. Use a shaded presentation for an edge-free 3D appearance; the plugin does not silently change the entire view's display settings.

API verified against installed Revit 2027 XML documentation and assemblies: `DirectShape.SetShape(IList<GeometryObject>, DirectShapeTargetViewType.Plan)`. Plan representations accept curves/points; the Default representation continues to hold solids.

Core regression tests verify that strip plans omit internal station cross-edges/diagonals and intersection plans omit centre rays. The opt-in Revit test exports before/after images and checks unchanged 3D geometry signatures, volumes, element references and persistence after save/reopen.
