# CFL Engineering Workbench version log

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
