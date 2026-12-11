# CFL Engineering Workbench version log

## 1.2.21 | 2026-12-11 | 25

- Curve PDF filenames now end in the document language (EN or CN) and local export time (yyyy-MM-dd-HH-mm-ss), including clean copies and batch exports. Bilingual GA, SEC and PID drawing filenames are unchanged.
- Added density-aware cP and cSt viscosity entry, including support for density in lb/ft³. Existing duties still use cP internally and blank viscosity retains the water default.
- Known limitation carried over from 1.2.20: GA configurations requiring the absent M12x220 template block cannot generate a drawing.

## 1.2.20 | 2026-12-11 | 24

- Corrected the X 100-450 impeller range to 350-458 mm for selection, trim interpolation and curve reports. The 186 m3/h at 235 m duty remains at 414.82 mm. All 36 Z chart sizes passed the 2,950 rpm selection check.
- Added 154 BB3 MSD/MSD2 curve records, with 126 enabled sheets checked against stage limits. Preserved explicit minimum flows and distinguished documented water minimum flows from reference-only NPSHr markers.
- Improved XO-family efficiency and shaft-power plot continuity, added the editable equipment worksheet and updated GA configuration options.
- Known limitation: GA drawing generation fails for configurations that require block `M12x220`, which is absent from the current template.

## Daily | 2026-12-11

- Added a Linux cloud development setup and smoke check for the web application. No application version change.

- Added language and export-time suffixes to individual and batch curve PDF filenames, preserving the suffix when names collide.

- Added cP and cSt viscosity input on the pump-selection form. Unit changes preserve the liquid viscosity using the entered density (kg/m³ or lb/ft³); a blank viscosity still uses the water calculation.

- Corrected the X 100-450 (XE, 2,950 rpm, OH_676) full impeller from 450 to 458 mm to match the confirmed 350-458 mm range. Selection, trim interpolation and report curves use the corrected diameter with the original hydraulic points.

## Daily | 2026-12-10

- Applied the Sulzer MSD/MSD2 manual's water MCSF at the published inlet NPSHr start and the AHLSTAR continuous-flow convention on identified APP/EPP/NPP/WPP sheets. Exact catalog limits still take priority. Unverified curves retain reference-only plot labels; neither a thermal minimum nor a lower approved flow is inferred.

- Kept catalog MCSF lines on performance curves. Where no MCSF is stored, the preview and reports now mark the selected inlet NPSHr curve's starting flow as a reference, not a certified limit. This applies to BB3 MSD/MSD2 and the other pump families; selection limits are unchanged.

- Imported 154 new BB3 curves under XDA (MSD-479 through MSD-632) from the 50 Hz MSD and MSD2 books; the existing BB3_418 was not duplicated. The library retains each printed pump type, hydraulic size, drawing number and source page. Stage selection uses the model-specific CW/CCW dimensional tables matched by suction arrangement, including the separate P/R table. 126 new curves are selectable; 22 earlier revisions and six sheets with unresolved diameters are retained for review.

- Checked all 36 sizes on page 2 of the Z 50 Hz book against their individual 2,950 rpm sheets. Restored six missing two-pole sizes, applied the published subtype restrictions and added digitized high-speed head, shaft power and NPSHr data for 100-450, 150-450, 200-450 and 250-400. Paired trim diameters are displayed together. Other speed bands retain their existing data.

- Replaced the separate equipment, motor, configuration and batch-edit controls in Submissions with an inline equipment worksheet. Kept per-equipment review and locked selection values, and renamed project settings to 基本信息.

- Changed the best-efficiency point (BEP) dot and its legend symbol to match the green efficiency curve in the preview and exported reports.

- Added optional per-equipment GA settings to the submission form and batch editor: self-priming with expeller, casing jacket, baseplate drain pan and centerline offset. Settings are stored with the project; GA block selection is unchanged.

- Replaced the embedded general arrangement (GA) drawing template with the supplied GA-MOD.dwg. GA generation rules and the PID and SEC templates are unchanged.

- Rounded changes of slope on XO-family plots with a shape-preserving fit rather than smoothing redundant sampling-grid points. Retained the rated duty, source endpoints, and the power calculated from the displayed head and efficiency.
- The XO plot omits the BEP marker and its derived report values when the efficiency trace does not bracket a peak.

- Corrected interrupted XO, XAO and XEO efficiency and shaft-power plots in the preview and exported curves. The plot now uses the crossings of the rated head curve and the original efficiency contours, and interpolates only between supported values. Selection limits and the source data are unchanged.

## Daily | 2026-12-09

- Restored the 66% efficiency contour on XO-017 (50-200 at 2950 rpm), closing the gaps in the XAO and XEO efficiency and calculated shaft-power plots.

## 1.2.19 | 2026-12-09 | 23

- Smoothed the XO, XAO, and XEO head, efficiency, NPSHr and shaft-power plots in the preview and PDF. Bridged short efficiency gaps only between comparable readings and left the selection calculation and its limits unchanged.

- Added the XO selection-verification catalog with XAO and XEO models, original sizes, and 110 new curve numbers (XO-001 through XO-110). Kept the source drawing numbers and compared matching 50/60 Hz sheets without substituting speed-scaled data during selection.
- Added digitized head, NPSHr, and efficiency contours at catalog RPMs. Estimated shaft power from the calculated duty and efficiency, and held sheets with conflicting size or flow information for review.
- Verified the six fitted traces in 315 reports across 105 source sheets and all three model names, at 50 Hz and 60 Hz. Five sheets did not have a verified selectable duty point in this check.
- Shared the ZE7/ZE8 GA accessory and dimension blocks, including `lengqueshui8` and `tuxingQ8`. Kept the existing right-hand exchanger name `huanreqi8you` and the separate ZE7 pump outline and database.

## Daily | 2026-12-08

- Indexed 110 published ZAO/ZEO curve sheets under ZO. Enabled eight scans verified in 50/60 Hz pairs for 25-200, 40-200 and 100-250 at the printed RPMs. Held other curves for digitization. NPSHr comes from the selected sheet, with no cross-speed extrapolation.

## Daily | 2026-12-07

- Start the preferred operating region unchecked on every workbench load, even if an older build saved it as enabled. The option can still be turned on for the current page.

## 1.2.18 | 2026-12-07 | 22

- Kept manual adjustment and estimate notes in the pump preview only. Chinese and English curve PDFs retain the rated values and curves without those notes in the legend or table.
- Added a batch command to export only confirmed equipment curves to a chosen folder without changing the project folder.

- Hid preferred operating region shading and its legend entry by default. Users can still turn it on for previews and exports.

- Updated the bundled ZTools flange data to use HG/T 20615 and Class notation. Normalized legacy nozzle and connection labels when generating drawings without changing ASME labels.
- Kept optional title-block text blank in GA, SEC and PID instead of printing Excel's numeric zero. Numeric drawing values are unchanged.

## Daily | 2026-12-06

- Verified X/Z 80-250 (`OH_727`) at 95 m³/h and 90 m against HydCalc and added it to the 2975 rpm reference-speed selection. The original curve data is unchanged.

- Added a labeled 2975 rpm reference option for the exact X/Z 100-250 model at 50 Hz when the default 2950 rpm cannot make the requested head. Fixed speeds and flow and NPSH limits remain enforced.

## Daily | 2026-12-04

- Added a preferred operating area toggle for the curve preview, print, and single or batch PDFs. It hides the shading and its legend entry together without changing selection limits or warnings.

## Daily | 2026-12-03

- Blocked curve output while rating edits are unapplied and batch output while a changed rating awaits confirmation. Shaft and recommended motor power display in kW or hp without changing the calculation.

- Enabled per-stage viscosity correction for XDA 100-70 and BB3_418. Restored the 3–12 stage limit for XDA 100-70, kept its 0–5% trim allowance, and flagged water-only imports in the curve library.

- Added Celsius and Fahrenheit temperature entry, and made the available NPSH input follow the head unit (meters or feet).

- Updated XDA 100-70 to support 3–14 stages and a diameter-dependent 0–5% trim head allowance, replacing the fixed 5% calculation.

- Added an independent kg/m³ or lb/ft³ density input and an optional second flow marker on the rated head curve. The second point is also shown on curve PDFs and does not change pump sizing.

## Daily | 2026-12-02

- Removed the top flow-axis titles from English and Chinese curve PDFs while keeping the alternate flow ticks and the selected-unit bottom titles.

- Aligned the PDF's English Max, Min, and Rated labels near the curve starts in both languages. Kept chart estimate notes in the preview and displayed both unit systems in the PDF table, with the selected system first.

- Shortened the curve PDF heading to show the pump model, stage count, and speed. Moved the legend out of the head plot and reported the trim head allowance in the performance table.

- Moved the PDF legend into the upper-right header space, restoring the full plotting width for all three aligned flow scales.

- Added preliminary XDA 100-70 trim selection with a 5% head allowance, in-range power and NPSHr estimates, and unchanged measured full-impeller data.

- Corrected XDA 3x6x11.75A (BB3_418) from the supplied 2960 rpm drawing, with five impeller head/power traces and a shared NPSHr trace.

- Organized the in-app version log by Shanghai calendar date. Only the current day is in progress; older daily records appear as released.

- Published native BB3 and registered BB3 LO curves together under XDA without changing their source sizes, curve numbers, suction data, or review holds.

- Matched curve axes to the selected input units in the preview and English/Chinese PDFs. Added alternate flow and head scales and kept efficiency on a separate 0–100% scale.

- Added Metric and US GPM duty input units. Flow and head convert in place, while selections, batch records and reports retain their metric calculation basis.

- Added PDF branding by drawing company. 大连瑞升泵业有限公司 uses the RISEN logo without a background watermark; the default 大连凯乐泵业有限公司 retains the original CFL branding.

- Added a shared watermark-free PDF export switch for pump curves and GA, SEC and PID drawings. Clean curve PDFs also omit the top-left logo. Clean copies use the `_Clean` filename suffix and keep the original drawing revision.

- Exact series and model searches can show a hydraulically valid curve outside its preferred flow range, with an operating-range warning. Minimum stable flow, measured curve limits and NPSH checks are still enforced. General searches retain their existing limits.

- Added a pump model filter after the series selector, including batch selection and curve exports. Applied viscosity correction to selectable A and APP digitized curves, including their plotted head, efficiency, power, and estimated NPSHr.

- Removed the obsolete MZA pump-end bulkhead and extended the two tray channels and sloped drip tray to the front web. The baseplate drain now exits at the front; the pump and Plan 23 + M piping stay in place.

## Daily | 2026-12-01

- Continued the full longitudinal MZA side-channel section to both frame ends. Both flanges now extend with the web, while the rail mounting-hole geometry and overall footprint stay fixed.

- Replaced the MZA frame's flat outer end plates with U-section front and rear cross-channels. The P5400 outline, original equipment positions and front drain access are preserved.

- Kept both MZA side channels at the 2100 mm Inventor length and replaced its LK1 bearing pedestal in the P5400 preview with the original LK2 top plate and two support webs. The pump-side foot and piping stay in place.

- Matched the MZA baseplate preview's nominal outer frame to the P5400 Inventor workbook (2100 × 1065 mm with 140 mm rails), retaining the original MZA mounting geometry and archived P5400 unit and pipe positions.

- Added an in-place P5400 baseplate swap for the SolidWorks MZA100-2200 / 200L (3-071 2037G). The alternative aligns to the archived pump pads without moving the pump, motor, cooler or Plan 23 + M piping. The viewer flags unchecked mounting interfaces; both native MZA samples remain available as standalone references.

- Restored the 12 grout openings and 24 vent openings on the archived P5400 deck from the Inventor assembly features. Recorded Ø108 × 4 as the normal grout sleeve size and Ø76 × 4 for limited clearance only.

- Added an archived ZA100-2200 P5400 unit preview with the saved baseplate, WDK9045 cooler, Plan 23 and project M tubing. Verified both physical motor support plates are present and excluded the two hidden construction surfaces.

- Added pump-unit selectors for API 682 flushing, seal support, and project cooling in the 3D viewer. Saved choices are kept separate from verified routing.

## Daily | 2026-11-30

- Expanded the verified bare-shaft library across ZA7, ZE8, ZE10, and ZF10. ZE8 uses f without a fan and f* with a fan; ZE10 and ZF10 use f* for all supported cooling options. Shaft-positioned variants are checked for locating-register engagement and solid interference.

- Added Pumps0 casing and cover assemblies and bare-shaft exterior configurations after checking the workbook dimensions, mating geometry, and Inventor solid interference. The viewer distinguishes web-only placements from saved Inventor subassemblies.

- Generated the remaining matched Pumps0 previews. When Inventor cannot write an iPart member, the exporter can save its calculated native solid as a separate part after verifying the row, volume, face count, and bounds. The viewer identifies these standalone copies.

- Matched original Pumps0 parts by engineering pump size, bearing frame, API edition, and BOM drawing number. Added a parts register with the matching bare-shaft workbook dimensions and separate original CAD previews.

## 1.2.17 | 2026-11-30 | 21

- Added English and Simplified Chinese options for individual and batch pump-curve PDFs. Plot titles, axes, legends, and data-sheet labels use the chosen language and a bundled Unicode font.
- Fixed the Android Quit button by using a native confirmation that closes the offline workbench without deleting saved projects.

## Daily | 2026-11-29

- Matched three saved ZA assemblies to API 7 and four ZF project assemblies to their API 10 wet-end drawings. Added a separate native-fit-checked ZE8 150-3500 casing and cover subassembly.

- Restricted standard 3D choices to ZA API 7, ZE API 8/10 and ZF API 10. Untagged and other-edition models remain in the archive.

- Separated pump series, API edition, engineering size, and bearing unit in the 3D picker. QWL, QFL and QSL show cooling descriptions and missing models are not selectable.

- Regenerated missing ZA, ZE and ZF casings and covers from their original Inventor iPart factory rows. The viewer identifies the originating Excel row and keeps these parts separate from verified assemblies.
- Linked the ZA, ZE and ZF bare-shaft workbooks to the saved pump configurations by size and bearing frame. Dimensional references and unresolved matches are shown without changing CAD placements.
- Fixed loading of saved assemblies with unnamed CAD occurrences, including ZF100-3500.
- Removed temporary catalog-based 3D layouts. The viewer lists saved CAD assemblies and source parts only.
- Recovered saved ZA40-2250 and ZA150-3315 assembly placements from Inventor archives. Cross-checked both casing and cover drawing numbers against the pump BOM.
- Imported the ZE80-2315 API 8 STEP geometry as separate components, retaining saved placements and verifying the casing, cover, and bearing-frame identity.
- Added the archived ZF25-2200 API 10 bearing subassembly. The QFL, QWL, and ZFL files have identical saved geometry and are grouped as one reference.
- Added pump-level previews from saved ZA, ZE8 jacketed, and ZE/ZF project assemblies. Project assemblies without an edition marker are labeled separately.
- Separated ZE8 and ZE10 part views and Z8/Z10 bearing-frame views. Pump assemblies show their casing, cover, and bearing-frame identity without substituting other editions.

## 1.2.16 | 2026-11-29 | 19

- Expanded the 3D preview to ZA, ZE, and ZF casing and cover references, and to verified bearing-frame and drain subassemblies. Standalone components are not presented as complete pumps.
- Added the Three.js pump assembly previewer with component selection, visibility, and exploded views. The first verified CAD configuration is the ZE100-2250 API 8th edition bare-shaft assembly.
- Stored assembly placements and exact CAD revisions with reusable GLB part assets. A compatible XE selection can open the dimensional reference without assigning a mechanical configuration to the selection.
- Preserved original Inventor solid references for future STEP export. The display mesh is not a STEP export or a fabrication model.

- Kept catalog stage limits internal to selection. The on-screen result and curve report show the selected stage count only.
- BB4/BB5 selection defaults to single suction and requires an explicit choice for a double-suction first stage.
- The selection status is shown in the application only, not on exported or printed curve reports.
- Made the version-log window movable by dragging its title bar.
- Fixed clipped version-history notes when a browser still has the previous workbench stylesheet cached.
- Made the version log resizable by dragging its borders and corners. The history table adapts to the window width.
- Reorganized the version log into release and revision tables; restored earlier verified build records.
- Added a Version Log folder in Visual Studio. Build, Rebuild, and Publish embed the release notes and available Git revisions in the app.
- Added build-time line counts for both application source and the full project. The full count includes tests, tools, and build files; both exclude bundled third-party libraries, data files, and generated output.
- Added preliminary fixed-speed impeller trim estimates for XMC, XMD, and XMR when all stages use the same BB4 LO curve. Mixed LO combinations remain unavailable until a compatible native first-stage curve is confirmed.
- Enabled separate first- and later-stage impeller diameters for source-linked BB4/BB5 combinations. Both curves are evaluated at the same flow and speed, and NPSHr comes from the first stage only. GSG/XMR is marked in-line only.

## 1.2.15 | 2026-11-27 | 18 | 08ee8694e5

- Added an in-app version log with release notes and recent committed revisions.
- Unified the web, Windows installer and mobile package version numbers.
- Build output keeps a snapshot of Git revision summaries when history is available.
- Added 40 BB4 LO curves for XMC and XMD, with preliminary reuse under XMR (BB5).
- Updated XDB, XDC, XDA, A33-100, and APP33-100 curve data and selection.
- Added pump datasheet import, batch review, and manual efficiency and NPSHr adjustments.
- Improved ZTools batch input review and local workbench connection recovery.

## 1.2.14 | 2026-11-21 | 17 | 05e89b770e

- Imported 51 BB2 drawing records, of which 36 were enabled for selection in this build.
- Added the AHLSTAR curve index and enabled selection for supported digitized curves, including A 23-40 (K50551).

## 1.2.11 | 2026-11-21 | 14 | 8b73c8b620

- Smoothed performance plots and added PDF curve exports with duty and pump data.
- Added project folders, batch pump selection and drawing exports, and viscosity correction.
- Updated ZTools pump handoff, motor options, and GA/SEC/PID documents, including CFL watermarks.
- Added Windows installer and Android offline packaging to the project.

## 1.2.0 | 2026-11-19 | 3

- Android test build. The archived APK includes the workbench and its offline assets.

## 1.1.0 | 2026-11-19 | 2

- Android test build. The archived APK is the earlier launcher without the bundled offline workbench.

## Web workbench | 2026-11-18 | | 9f10d048ed

- First recorded combined web workbench: pump selection, curve lookup, and ZTools drawing submissions.

## Repository created | 2026-11-18 | | 3d4127d7bf

- Initial CFLbidtools repository commit. No application version was recorded.
