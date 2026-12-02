# Baseplate structure and parameter sources

## P5400: confirmed assembled geometry

- Source: `C:/Data/ORE/2009-7105/2009-7105_P5400`. Activate the project's `.ipj` first. The fabrication geometry is in the baseplate subassembly, not in the pump hydraulic data. No original CAD or workbook was edited.
- The GA shows a 2100 × 1065 mm baseplate and 140 mm main-channel height. The deck part (`集液板.ipt`) links `底座参数表.xls` and has just a derived reference plus an extrusion. The original part body has six faces and **no** holes.
- Viewed in the baseplate's assembly context, the same solid has 42 faces: six original faces, 12 cylindrical walls of Ø77 for grout, and 24 cylindrical walls of Ø15 for vents. Grout is cut by the `灌浆孔4` seed, its rectangular pattern, and `Hole 20`. Vent holes come from `Hole 13`, `Hole 14` and its pattern, and `Hole 17`. The finished occurrence is used in the viewer; no cut centers are taken from screenshot pixels.
- The linked workbook has a shared `inventor-fx` parameter block with upstream `GA`, `BASE`, `PUMP`, and `MOTOR_V0` data. Examples: `B1` takes rail length from `GA!D9`; `B18` switches tray thickness at 2000 mm; `B56` sets motor support count from motor center height; `B70` supplies the archived Ø77 cut diameter. A count expression in the workbook is not a substitute for checking the actual final features and patterns.
- The grout sleeve is a separate part specification. The current preview does not infer or place sleeves where the archive has no sleeve geometry.
- Reproduce the finished-deck mesh with `Inspect-P5400Deck.ps1 -ExportDeck` in an idle Inventor 2022 session. The exporter reads the finished occurrence, checks the original part frame, counts both kinds of cylindrical wall, and closes the temporary export document without saving. Stage the resulting `p5400-deck-with-openings.obj` alongside the archived unit mesh plan before packing.

## Grout sleeves and vent openings

Catalog source: `C:/Data/Baseplate/Solidworks/底座标准件-2026062501/灌浆孔.pdf`, the PDF counterpart of the CAXA `.exb` drawing. The drawing specifies outside diameter `D`, wall `S`, and height `H` in millimetres; bore is `D - 2S`. The sizing policy is captured in `BaseplateGroutSizes.json`.

| Selection | D × S | H | Bore | Use |
| --- | ---: | ---: | ---: | --- |
| 76# | 76 × 4 | 10 | 68 | Limited clearance only |
| 108# | 108 × 4 | 15 | 100 | Default for a new baseplate |
| 140# | 140 × 4 | 20 | 132 | User-specified |
| 159# | 159 × 6 | 25 | 147 | User-specified |

Deck cut diameter, sleeve size, and vent diameter are independent fields. The archived Ø77 cut is not a rule for new designs. Use the selected assembly/detail drawing for cut allowance, center coordinates and sleeve mounting; do not inherit those values from the part drawing or from another pump's baseplate.

## Representative model families

| Sample | What drives the geometry |
| --- | --- |
| Inventor ZA V2 | `底座参数表.xls`, `inventor-fx`; pump and driver dimensions, section lookup, support count, frame and deck shape. Same parameter names as P5400, different cached values. |
| Inventor ZE V2 | `设计参数.xls`, `链接参数`; outside envelope, rail and grout-channel section, support counts, offsets, mounting and service options. The reviewed sample has Ø77/11 grout and Ø14/24 vent parameters. |
| Inventor ZF V3 | `设计参数.xls`, `Sheet1`; similar named rail and plate drivers, different pump support-count and grout-position rules. The reviewed sample has Ø77/10 grout and Ø14/20 vent parameters. |
| SolidWorks MZA semi-drip-tray assembly | Native tree has 261 top-level features, 46 equation entries, and an embedded Design Table (not externally linked in this saved assembly). `MZA主界面.xlsx` holds dimension assignments, component configurations, suppression and pattern entries; the separate pump-pad table holds its own size-specific data. Keep the Excel calculation input and embedded CAD configuration distinct. |

Additional Inventor examples are present for SM, MC, MD, MSD, GSG, ZEG, ZU, CD8 and BBTD. These are a sample inventory, not verified configurations for the Workbench.

## SolidWorks MZA reference and P5400 fit

The imported MZA sample has `50-250` pump pads and `200` motor pads. The
`Default` model reports `L@Plane2 = 1950 mm` and `B@Distance6 = 700 mm`.
Those match the saved workbook case, but `i@Distance7` is 300 mm in CAD
and 255 mm in the workbook. The preview uses saved CAD geometry, not
replayed spreadsheet values. SolidWorks did not return a solid for
`Mirror立板1-11`; the viewer flags it as unresolved.

The MZA workbook does have `100-200-200` on row 393 of `MZA外形尺寸表`.
That row is 1840 mm long at LK1 and 420 mm shaft height. The P5400
ZA100-2200 with a 200L motor is 2100 mm long at LK2 and 400 mm shaft
height. Matching nominal pump size and driver frame does not reconcile
these mounts. The saved 50-250 sample remains a standalone reference
and is not available in the P5400 baseplate-style selector.

## Supplied MZA100-2200 / 200L assembly

The later supplied folder `Solidworks/2022-11-11-1` contains a saved
`Default` SolidWorks model for `100-2200` with two 200-size motor seat
parts. The paired workbook selects `100-2200` and `200L` on `Sheet1`,
with drawing `3-071 2037G` and lookup key `100-2200-200` in
`MZA外形尺寸表`. The saved CAD and workbook agree on nominal 1840 mm
length and 675 mm width. All 84 visible solid occurrences exported;
the saved source was imported read-only, with no add-in rebuild needed.

This confirms the requested MZA pump and motor size, but not a mounting
match to P5400. Its native bearing-support configuration is LK1 and the
workbook shaft center is 420 mm; P5400 remains LK2 at 400 mm. For the
in-place preview, the MZA length axis maps to P5400's negative Z axis.
The rigid transform aligns the center and top plane of the pair of pump
pads: MZA (265, 80, 0) to P5400 (0, 200, -455) in mm, in the viewer's
Y-up frames. Only the archived baseplate subtree is swapped. Pump,
driver, bearing foot, and Plan 23 + M pipework retain their original
placements. The driver feet, bearing support and piping support anchors
still require a fit check before use for installation or fabrication.

### P5400 workbook outline

Only in the installed preview, the MZA outer frame now uses the cached
P5400 `底座参数表.xls` GA dimensions: `GA!D9` length 2100 mm,
`GA!D15` width 1065 mm, and `GA!D20` main channel height 140 mm.
The outer rail faces use the P5400 length datum and centerline. These are
nominal frame dimensions; they exclude lifting lugs, terminals and other
attachments. The saved MZA mounting elevation and standalone CAD remain unchanged.
The builder extends the CAD end profiles of boundary members and the
connecting spans. It retains the grout openings,
mounts, and unchanged pump, motor, and piping positions. At both ends,
945 mm cross-channels now join the two main rails. Each cross-channel
uses a 140 × 60 mm U-section with the web on the outside and flanges
pointing into the frame. The preview uses straight 8 mm walls based on
the workbook's nominal web thickness (`inventor-fx!B5`), not a surveyed
rolled-section detail. The inner SolidWorks bulkhead is removed in the
mounted preview. The two longitudinal tray channels and the sloped tray
reach the inside face of the outer front web. The front flanges are
relieved at both channel joints; the tray keeps its original slope and
the drain fitting follows it to the new low point. Check drain access,
channel connections and clearances before engineering use.

Both MZA side channels individually span the P5400 frame from 0 to
-2100 mm along the viewer shaft axis. The native rail's rounded flange
cutbacks leave only the web at its end faces. The outline builder
continues the complete native U-section from 60 mm inside each original
end, ahead of the first mounting holes. Both flanges reach the new ends
and the rail geometry at the mounting holes is unchanged.
The mounted variant replaces the
four native MZA bearing pedestal parts with the archived P5400
`泵中底脚板:1` and `泵支撑板5:1/2` using their original placements.
The 80 × 80 mm plate is 25 mm thick (`inventor-fx!B44`); both web
plates are 15 mm thick (`inventor-fx!B42`). Its 240 mm top face
matches the bottom face of the original LK2 bearing foot, which
stays in the P5400 unit. The interface between the imported webs
and the MZA crossmember still needs a weld and clearance check.

After packing the native SolidWorks model, run
`node deploy/Pump3D/Build-MzaOutline.cjs wwwroot/pump-models/catalog.json <P5400 workbook path>`
with the reviewed workbook revision. The resulting meshes are for the
web preview only; no native SolidWorks or Inventor files are modified.

## Design and verification inputs

1. **Configuration:** baseplate family, tray type, pump mounting arrangement, driver type/frame, coupling and clearance options. Resolve configuration before assigning component sizes.
2. **Interfaces:** pump shaft centerline and foot drillings; motor shaft centerline, foot drillings and shaft end; coupling gap; project/foundation anchor layout. Keep these distinct from overall rail and deck dimensions.
3. **Structure:** main rail and cross-member profiles, cross-member positions, deck thickness and slope, pump and motor pad height/thickness and support quantities. Look up pad/channel profile by the selected family; do not scale a reference mesh.
4. **Fabrication features:** anchor and levelling patterns, grout/vent openings, drain connection, lift and earthing components, and piping supports. Apply cuts at the assembly level if the source does, and validate the resulting solid after pattern/suppression rules.
5. **Verification:** record source CAD revision, workbook sheet/parameter, selected variant, actual distances/diameters/counts, support contact, and clearance checks. Only publish a configuration once source geometry and placements agree.
