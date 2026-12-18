# Historical DirectShape-only release

**Superseded:** native Floors were restored at the user's subsequent request. Both output modes are active; see [DUAL_OUTPUT.md](DUAL_OUTPUT.md). The historical migration/dependency details below still describe explicit native-to-DirectShape conversion.

# DirectShape-only output — Revit 2027

Following the user's explicit instruction to remove native Floors, every generated component now uses closed-solid DirectShape output: pavement, sidewalk, curb, shoulder, other section components, intersection pavement and return bands. The native Floor builder and the output-mode selector have been removed.

The old numeric `EditableFloors` value is retained only for reading existing project definitions. It cannot select a native output backend. New, edited and regenerated roads save DirectShape mode.

## Existing roads

1. Save the current RVT, then restart Revit to load the updated add-in.
2. Use Generate / Update on a road, or Apply network to Revit for a connection.
3. Generated Floors owned by Road Designer are replaced with DirectShapes calculated from the saved alignment, profile and section. In a connected network, affected road components and the intersection are migrated together.

Migration follows the parametric road design. Manual Floor shape/contour edits are not reverse-engineered into the design. Old native Floor protection flags are cleared for the converted components. Protected DirectShape components and manually moved/edited DirectShapes retain the existing conflict handling.

Native Floors that are not tagged as Road Designer components are not conversion targets.

## Dependency error correction

The previous generic message "Road update would remove a dependent element outside the generated road" could block old Floor replacement because internal Revit helper records were not registered by earlier builds, or because old/new Floors became related during replacement.

Replacement now probes deletion in a SubTransaction and rolls it back before proceeding. Allowed elements are the owned road/intersection components, their registered auxiliaries and owned sketch entities, and Revit's opaque parameterless model helper records (exact base Element type, no category, not view-specific, no Extensible Storage, no ordered parameters). Other elements are reported by ID/type/name and the entire operation rolls back. This keeps user geometry, annotations, views and custom storage outside the replacement set.

Old owned geometry is removed inside the rollback-protected transaction before new DirectShapes are created. No old/new native Floor auto-join cycle is introduced. The outer network transaction group still restores all previous geometry and definitions if generation fails.

## Validation

- Build and core/WPF tests target Revit 2027 only.
- UI regression verifies that a legacy Floor-mode road opens in DirectShape mode and exposes no Floor selector.
- The opt-in DirectShape host suite migrates a legacy Floor fixture with deliberately missing auxiliary registrations, checks all generated outputs are DirectShapes, preserves an unrelated native Floor, saves/reopens and updates again.
- T/X/Y and curved-junction host fixtures use DirectShapes only and exercise update/persistence/manual movement conflict handling.
- Copied user fixtures are tested separately from the open/original user RVT. Their originals are never saved by the fixture runner.
