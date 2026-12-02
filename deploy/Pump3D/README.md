# Pump assembly preview

The workbench's **三维模型** view loads GLB display meshes from
wwwroot/pump-models. It does not require Inventor or an internet connection after
the assets are installed. The browser-based PWA caches models as they are viewed.
The first reviewed pump configuration is ZE100-2250, API 8th edition, bearing frame
Z8-LK2-QWL, John Crane C/14425LK2, warm-up/drain 2204901282.
The original assembly omits the impeller, motor, and baseplate. No replacement
geometry has been added.

Additional pump previews use the exact saved placements:

| Model | Casing | Cover | Bearing unit | Basis |
| --- | --- | --- | --- | --- |
| ZA40-2250 | 0104069566 | 1104081148 | Z7-LK2-QWL | Archived ZA40-2250.0002.iam, pump BOM row 82 |
| ZA150-3315 | 0104069592 | 0104069648 | Z7-LK3-QWL | Archived Assembly2.0001.iam, pump BOM row 423 |
| ZE80-2315 (ZE8) | 0104099694 | 0104090305 | Z8-LK2-QWL | Original GA STEP, pump BOM row 264 |
| ZA100-3500 | 0104069758 | 0104069389 | Z7-LK3-QWL | Assembly2.iam, pump BOM row 387 |
| ZEG50-2250 | 0104099597 | 1104081683 | Z8-LK2-QWL | Jacketed source assembly, ZE8 pump BOM row 158 |
| ZE25-2200 | 0104093773 | 1204642122 | NEP 2 without fan | Original SPDE order 103452-050, API edition not confirmed |
| ZF150-3400 | 0204640312 | 0104091794 | NEP 3 | Original SPDE order 103482-050, API edition not confirmed |

The other ZF project records retain their individual order/variant IDs and the
exact saved mates. When the main solids match but documented auxiliary parts
are unavailable, the viewer enumerates the missing occurrences. A source with
a missing bearing frame or a ZE/ZF identity conflict is not loaded.

The SPDE units use exterior shaft-end and bearing-frame solids.
Their parts are not treated as internal component models or as standard
released BOM combinations. The viewer lists absent items instead of filling
them with stand-ins.

ZE10 components and Z10 bearing units are separate from ZE8/Z8. No ZE10
pump-level assembly is supplied: a cover drawing such as 1204903972 can
refer to different CAD revisions, and an edition-correct bearing unit needs
its own verified mating positions. Do not reuse ZE8 placements for ZE10.
The current file named ZA40-2250.iam references a ZE8 volute and cover. The
separate archived ZA40-2250.0002.iam matches the ZA40-2250 BOM and is used.
The file named ZF25-2200_103452-050.iam references the ZE25 casing and cover,
so it is not offered as a ZF pump. The three archived ZF25-2200 API 10 bearing
files have identical occurrence references and matrices. They appear as one
bearing subassembly, not as separate cooling geometries or a complete pump.

The ZA, ZE, and ZF part categories show individual saved casing and cover solids
matched to the pump BOM by drawing number and component role. The bearing-frame
and drain categories show independent Inventor subassemblies with original
placements. Unresolved, obsolete, or ambiguous references are recorded but not
displayed as model matches. An isolated component with a source marked as needing
an update is explicitly shown as a saved-state preview.

## Catalog contract

External workbook dimensions are reference data, not CAD placements.
Additional assemblies require confirmed mating references and configuration.
Match-SavedEditions.cjs checks existing assembly hashes, drawing-number pairs
and the matched size/frame row before assigning an edition. For ZF project
models, API 10 identifies the matched casing and cover; the saved NEP bearing
exterior is not identified as QWL, QFL or QSL.

Pack-CheckedWetEnd.cjs adds the checked ZE8 150-3500 casing/cover subassembly
only after an Inventor solid-interference test and a re-read of the assembly's
two saved part transforms and revision hashes. It is not a whole-pump model.
The dimension panel uses dimension-references.json, scoped by exact assembly
ID, family, size, bearing frame and CAD API edition. Values retain the workbook
millimetres, source sheet and row. An edition marker in the CAD catalog does not
certify the workbook dimensions for that edition. Candidate-only rows do not
provide dimensions or geometry to the viewer.

Models are keyed by the exact configuration, not only hydraulic size. An
optional selection mapping opens a **reference** model; it does not approve
or select the mechanical configuration. A model is a tree of assembly
occurrences. An occurrence has a parent-relative row-major transform in meters
and either children or a reusable GLB part. Source paths are relative to the
original Inventor library, and SHA-256 values identify the exact CAD revisions.
Keep placement matrices from the approved CAD assembly. Viewer-only explosion
offsets do not change the approved placements. Never reuse a part by drawing
number alone when multiple variants exist.

## Regenerate the library

Use Inspect-Assemblies.ps1 to read the saved placements and resolve exact
SPCN/SPDE paths before regenerating the added pump records. Build-Assemblies.cjs
validates casing, cover and bearing identities against the reviewed source
files and the applicable BOM rows. Only reviewed auxiliary omissions
are allowed. A known empty Inventor construction document contributes no mesh
and is checked by SHA-256 before being ignored.

The ZE80-2315 STEP uses an older placeholder at the assembly root. Its
component labels and drawing numbers identify the exact ZE8 casing and cover,
and the Z8 bearing frame and drain are separate saved subassemblies. Export the
pinned STEP with Export-Facets.ps1 using -StepSource and -StepSha256, placing the
results in step-ze80 under the work directory before packing. The published
catalog keeps the original component placements and source hash.

Prepare an empty output directory distinct from the input pilot catalog.
Keep the source audit files local.

~~~powershell
node deploy/Pump3D/Build-Library.cjs prepare '<audit-dir>' artifacts/pump-3d-library '<SPCN-3D-Library-root>' wwwroot/pump-models/catalog.json
powershell.exe -NoProfile -STA -File deploy/Pump3D/Export-Facets.ps1 -Plan artifacts/pump-3d-library/plan.json -Output artifacts/pump-3d-library/obj -ContinueOnError
node deploy/Pump3D/Build-Library.cjs pack artifacts/pump-3d-library/obj artifacts/pump-3d-library artifacts/pump-3d-library/site wwwroot/pump-models/catalog.json
~~~

Review coverage.json and verify the staged catalog and its referenced GLBs
before updating the site's pump-models directory. Coverage records the reasons
for skipped BOM cells and assembly references, plus model codes without any
matched part. Do not turn independently previewable parts into a whole-pump
record until the exact configuration and placements have been checked.

## Regenerate missing iPart members

Build-FactoryMembers.cjs reads the audited factory table and the BOM exclusions.
It selects a factory row only when the casing or cover drawing number has one
matching source after family filtering. The exporter checks the factory hash,
row name and generated filename, and asks Inventor to regenerate the solid
from an isolated factory copy. No member is created in the original library.
The generated part remains a standalone preview. Shared drawing numbers with
multiple factory revisions must be resolved before export.

~~~powershell
node deploy/Pump3D/Build-FactoryMembers.cjs prepare '<work-dir>' '<SPCN-3D-Library-root>' '<audit-dir>' '<coverage.json>' wwwroot/pump-models/catalog.json
powershell.exe -NoProfile -STA -File deploy/Pump3D/Export-Facets.ps1 -Plan '<work-dir>/plan.json' -Output '<work-dir>/obj' -ContinueOnError
node deploy/Pump3D/Build-FactoryMembers.cjs pack '<work-dir>' '<SPCN-3D-Library-root>' '<audit-dir>' '<coverage.json>' wwwroot/pump-models/catalog.json
node deploy/Pump3D/Verify-Library.cjs '<work-dir>/site'
~~~

For example, ZF150-4560 means discharge DN150, nominal impeller 560 mm and
LK4. Use ZF / 150-560 / 4 as the workbook key. The number does not identify
the API edition, cooling variant or mounting positions.
For new standard configurations use ZA API 7, ZE API 8 or API 10, and ZF
API 10. Existing project previews retain their original edition metadata.

### Verify the shaft-end position

The axial dimension is measured from the discharge centreline to the shaft tip.
ZA7 uses its own workbook's f where specified. ZE8 uses f without a shaft fan
and f* with QFL. ZE10 and ZF10 use f* regardless of the supported cooling
option. A missing value or an unsupported bearing variant is not substituted.

Plan-OriginalWetEnds.cjs can stage limited axial trials with its trial-gaps
action. Keep those results separate from the original fit cache. After a
native interference check, Promote-ShaftFits.cjs accepts a trial only when the
original coaxial locating surfaces remain engaged, the ORE/Pumps0 geometry
has the checked revision hashes, and the exact BOM and bearing unit match.
The inferred axial position is a display fit, not an approved gasket dimension.

### Extend to a pump unit

Keep complete-unit references separate from the bare-shaft picker. Use the
saved baseplate mounting points and the actual pump, motor, coupling, seal,
equipment supports and port locations. A baseplate style and a seal plan
number alone do not establish a route or mounting dimensions for another size.

Two ORE references have been located:

| Reference | Saved unit details |
| --- | --- |
| ZA100-2200, 2009-7105 P5400 | Standard ZA-style baseplate, Plan 23 with a WDK9045 cooler, project cooling M, saved fittings and routing |
| ZA150-2200, 2009-7081 P2862AB | Standard ZA-style baseplate and saved Plan 11 routing |

The ZA100-2200 archive preview uses 124 saved solid placements with the
archive's Z-up frame rotated to the viewer's Y-up frame, including
the four swept tube parts, fittings, WDK9045 cooler and baseplate.
Activate the archived `2009-7105_P5400.ipj` before opening the unit in
Inventor. Its workspace is correct, but the saved SPCN library location
has moved from `C:\Data\SPCN 3D packaging\SPCN-3D Library` to
`C:\Data\SPCN-3D Library`. After relinking the original part in a
temporary copy, Inventor confirmed that support plate 4 is a hidden
work surface with its extrusion suppressed. The two physical plate 3
parts share those positions and are included. Four route placeholders
and a grouting reference have no display solids and are excluded.
Build-OreUnit.cjs pins those
exceptions to the reviewed source file hashes and rejects any other
missing assets. M is a project cooling designation, not an API 682
plan number. Do not use this preview for manufacturing or assume the
same topology or mounting positions for a different unit.

`Read-SavedSolid.cpp` extracts stored part facets read-only through
Inventor Apprentice. Build it from an x64 Visual Studio developer shell
with `cl /EHsc /std:c++17 Read-SavedSolid.cpp ole32.lib oleaut32.lib`.
Use the paths and source hashes in `Build-OreUnit.cjs prepare`'s mesh
plan, saving each OBJ under `obj/<id>.obj` for the `pack` step. This
utility does not update documents or change CAD geometry.

## Regenerate the verified pilot

From the workbench root, with the source library and the saved Inventor
assembly-placements.json audit available locally:

~~~powershell
node deploy/Pump3D/Build-Pilot.cjs prepare '<assembly-placements.json>' artifacts/pump-3d '<SPCN-3D-Library-root>'
powershell.exe -NoProfile -STA -File deploy/Pump3D/Export-Facets.ps1 -Plan artifacts/pump-3d/plan.json -Output artifacts/pump-3d/obj
node deploy/Pump3D/Build-Pilot.cjs pack artifacts/pump-3d/obj artifacts/pump-3d wwwroot/pump-models
~~~

The exporter requires Inventor 2022 (or compatible interop specified with
-Interop). It uses an isolated session, disables automatic iLogic rules,
copies each original part into a temporary directory, and exports without
saving changes. Only the GLB assets and catalog are distributed with the app,
not the Inventor files, spreadsheets, or intermediate meshes. The bundled
Three.js addons are from three@0.180.0; their local import paths make them
usable offline without a browser import map.

## Future STEP export

Resolve the chosen catalog configuration and part revisions against the
authorized CAD library, relink the complete Inventor assembly to those original
solids, and use Inventor's STEP translator on the assembly with its normal
placements. Reject missing or mismatched revisions. Do not convert the GLB
triangles into a STEP file or use the viewer's explosion offsets. This release
does not implement STEP export.
# Original Pumps0 parts and assembly checks

Use the original Inventor `Pumps0/Z` directory as the part source. Read the
factory member tables with `Read-OriginalFactories.ps1` and the saved bearing
units with `Inspect-Assemblies.ps1 -OriginalPumps`. `Build-OriginalParts.cjs
prepare` joins the pump BOM to the original drawing identifiers and the
bare-shaft workbook by family, nominal size, and LK frame. Review the resulting
`plan.json` before running `Export-Facets.ps1` against that plan.

`Plan-OriginalWetEnds.cjs collect` identifies the native parts to measure.
After the interface audit, `plan` checks the Excel nozzle heights and casing
projection, common register, bolt layout, and compatible shaft extension.
`Check-OriginalWetEnds.ps1 -Work <work-dir> -NativeParts <short-folder>` checks solid interference and saves passing
casing/cover pairs as native subassemblies. Then run
`Build-OriginalParts.cjs pack` against the unchanged starting catalog, followed
by `Verify-Library.cjs`. Ship the staged catalog with the matching GLBs, not the
BOM spreadsheets, Inventor sources, or intermediate native part copies.
