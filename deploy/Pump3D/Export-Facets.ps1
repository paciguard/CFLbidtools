param(
    [Parameter(Mandatory=$true)][string]$Plan,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Interop = 'C:\Program Files\Autodesk\Inventor 2022\Bin\Public Assemblies\Autodesk.Inventor.Interop.dll',
    [switch]$ContinueOnError
)
$ErrorActionPreference = 'Stop'
[Reflection.Assembly]::LoadFrom($Interop) | Out-Null
Add-Type -Path (Join-Path $PSScriptRoot 'InventorMesh.cs') -ReferencedAssemblies $Interop
New-Item -Path $Output -ItemType Directory -Force | Out-Null
$parts = ConvertFrom-Json -InputObject (Get-Content -LiteralPath $Plan -Raw -Encoding UTF8)
if (Get-Process -Name Inventor -ErrorAction SilentlyContinue) {
    throw 'Close Inventor before starting the isolated CAD exporter.'
}
$exe = Join-Path (Split-Path (Split-Path $Interop)) 'Inventor.exe'
$process = Start-Process -FilePath $exe -ArgumentList '/Automation' -WindowStyle Hidden -PassThru
$app = $null
try {
    for ($attempt = 0; $attempt -lt 25 -and !$app; $attempt++) {
        if ($process.HasExited) { throw "Inventor exited: $($process.ExitCode)" }
        try { $app = [Runtime.InteropServices.Marshal]::GetActiveObject('Inventor.Application') }
        catch { Start-Sleep -Seconds 2 }
    }
    if (!$app -or $app.Documents.Count -ne 0) { throw 'Could not start an empty Inventor session.' }
    $app.SilentOperation = $true
    $logic = $app.ApplicationAddIns.ItemById('{3BDD8D79-2179-4B11-8A5A-257B1C0263AC}')
    if ($logic.Activated) {
        try {
            $logic.Automation.RulesOnEventsEnabled = $false
            $logic.Automation.RulesEnabled = $false
        } catch { $logic.Deactivate() }
    }
    $exporter = [CflPump3D.InventorMesh]::new($app)
    $copies = Join-Path ([IO.Path]::GetTempPath()) ('Cfl3D-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    foreach ($part in $parts) {
        if ($part.id -notmatch '^[a-z0-9-]+$') { throw 'Invalid part asset id.' }
        $folder = Join-Path $copies $part.id
        New-Item -Path $folder -ItemType Directory -Force | Out-Null
        $target = Join-Path $folder ([IO.Path]::GetFileName($part.path))
        Copy-Item -LiteralPath $part.path -Destination $target
        $file = Join-Path (Resolve-Path -LiteralPath $Output) ($part.id + '.obj')
        try {
            if ($part.revision -and (Get-FileHash -LiteralPath $target).Hash -ne $part.revision) { throw 'Source revision changed since planning.' }
            $exporter.Export($target, $file)
            Write-Host "$($part.id): $((Get-Item -LiteralPath $file).Length) bytes"
        } catch {
            $message = "Could not export $($part.relative) from $target. $($_.Exception.Message)"
            if (!$ContinueOnError) { throw $message }
            if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
            Write-Warning $message
        }
    }
} finally { if ($app) { $app.Quit() } }
