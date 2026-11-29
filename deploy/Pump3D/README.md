# Pump assembly preview

The workbench's **三维模型** view loads GLB display meshes from
wwwroot/pump-models. It does not require Inventor or an internet connection after
the assets are installed. The browser-based PWA caches models as they are viewed.
The sole verified whole-pump configuration is ZE100-2250, API 8th edition, bearing frame
Z8-LK2-QWL, John Crane C/14425LK2, warm-up/drain 2204901282.
The original assembly omits the impeller, motor, and baseplate. No replacement
geometry has been added.

The ZA, ZE, and ZF part categories show individual saved casing and cover solids
matched to the pump BOM by drawing number and component role. The bearing-frame
and drain categories show independent Inventor subassemblies with original
placements. Unresolved, obsolete, or ambiguous references are recorded but not
displayed as model matches. An isolated component with a source marked as needing
an update is explicitly shown as a saved-state preview.

## Catalog contract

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
