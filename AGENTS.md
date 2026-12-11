# CFL Workbench in Codex Cloud

Check out the application repository `paciguard/CFLbidtools`, not the parent engineering folder.
The initial cloud branch is `cloud/workbench-1.2.21`, based on the published v1.2.21 build 25.
Use the repo root for the commands below.

- Environment setup / maintenance: `bash scripts/cloud-workbench.sh setup`. Requires Bash, curl, Git, Python 3, and a Linux .NET 8 SDK with ASP.NET Core 8. Setup can install the SDK in the user's home and restores NuGet packages. Do not configure cloud jobs with a Windows loopback proxy.
- Offline acceptance after setup: `bash scripts/cloud-workbench.sh check`. Builds the web project and OfflineCheck, exercises X 100-450 / 36 catalog sizes, MSD/MSD2 selections and bilingual curve-PDF filenames, then checks the version endpoint of a temporary loopback server.
- For an interactive local preview in the environment, run `dotnet run --no-launch-profile --project CflWorkbench.csproj -c Release --no-build --urls http://127.0.0.1:3000` with the SDK on PATH. This is a development server, not a production deployment.
- Do not attempt the entire Visual Studio solution, Android packaging or native Inventor, SolidWorks, AutoCAD or Excel COM automation in the Linux check. Use the licensed Windows workstation for native CAD validation. The GA template's missing M12x220 block is a known separate issue.
- Use only the data already tracked in this application repository. Do not bring proposal folders, network shares, credentials, CAD licenses, customer drawings or a self-hosted Windows runner into the cloud environment.
