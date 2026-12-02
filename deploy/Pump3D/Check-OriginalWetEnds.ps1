param([Parameter(Mandatory=$true)][string]$Work, [Parameter(Mandatory=$true)][string]$NativeParts,
    [string]$Only, [switch]$RetrySave, [switch]$ChecksOnly)
$ErrorActionPreference = 'Stop'
$workPath = (Resolve-Path -LiteralPath $Work).Path
$partsPath = (New-Item -ItemType Directory -Path $NativeParts -Force).FullName
$interop = 'C:/Program Files/Autodesk/Inventor 2022/Bin/Public Assemblies/Autodesk.Inventor.Interop.dll'
Add-Type -Path (Join-Path $PSScriptRoot 'CheckInterference.cs') -ReferencedAssemblies $interop
Add-Type -Name InventorWindow -Namespace CflPump3D -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);
'@
if (Get-Process -Name Inventor -ErrorAction SilentlyContinue) { throw 'Inventor is already open.' }
$exe = Join-Path (Split-Path (Split-Path $interop)) 'Inventor.exe'
$process = Start-Process -FilePath $exe -ArgumentList '/Automation' -WindowStyle Hidden -PassThru
$app = $null
try {
    for ($i=0; $i -lt 90 -and !$app; $i++) {
        if ($process.HasExited) { throw 'Inventor exited.' }
        try {
            $candidate = [Runtime.InteropServices.Marshal]::GetActiveObject('Inventor.Application')
            $owner = [uint32]0
            [void][CflPump3D.InventorWindow]::GetWindowThreadProcessId([IntPtr]$candidate.MainFrameHWND, [ref]$owner)
            if ($owner -eq $process.Id) {
                if ($candidate.Documents.Count -ne 0) { throw 'The new Inventor session already has open documents.' }
                $app = $candidate
            }
        } catch { $startupError = $_.Exception.Message }
        if (!$app) { Start-Sleep -Seconds 1 }
    }
    if (!$app) { throw "The isolated Inventor process did not expose an empty session. $startupError" }
    $app.SilentOperation = $true
    $logic = $app.ApplicationAddIns.ItemById('{3BDD8D79-2179-4B11-8A5A-257B1C0263AC}')
    if ($logic.Activated) { $logic.Deactivate() }
    $tester = [CflPump3D.CheckInterference]::new($app)
    $reader = New-Object -ComObject Inventor.ApprenticeServer
    $results = [Collections.Generic.List[object]]::new()
    $resultsFile = Join-Path $workPath 'native-wet-end-results.json'
    $retryIds = @{}
    if ($RetrySave) {
        foreach ($previous in (Get-Content -LiteralPath $resultsFile -Raw -Encoding UTF8 | ConvertFrom-Json)) {
            if ($null -ne $previous.overlap -and $previous.overlap -le 0.01 -and !$previous.assembly) {
                $retryIds[$previous.id] = $true
            }
            $results.Add($previous)
        }
    }
    $cases = Get-Content -LiteralPath (Join-Path $workPath 'native-wet-end-plan.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($Only) { $cases = $cases | Where-Object model -EQ $Only }
    foreach ($case in ($cases | Sort-Object @{Expression={if ($_.model -eq 'ZF150-4560') {0} elseif ($_.variants.Count) {1} else {2}}},row)) {
        $a, $b = $case.pair
        $id = '{0}-api{1}-{2}' -f $case.model, $case.edition, $case.row
        if ($case.coverColumn -and $case.coverColumn -ne 'AB') { $id += '-' + $case.coverColumn.ToLowerInvariant() }
        if ($id -notmatch '^Z[AEF]\d+-\d+-api(?:7|8|10)-\d+(?:-(?:ad|af|ah|aj))?$') { throw 'Invalid case id.' }
        if ($RetrySave -and !$retryIds.ContainsKey($id)) { continue }
        $result = [ordered]@{id=$id; overlap=$null; error=$null; assembly=$null; occurrences=@(); layoutChecks=@()}
        try {
            foreach ($part in $a,$b) {
                if ((Get-FileHash -LiteralPath $part.path).Hash -ne $part.sha256) { throw 'Source revision changed.' }
            }
            $testingFiles = foreach ($part in $a,$b) {
                $folder = Join-Path $partsPath $part.id
                if ($part.factory) {
                    if ((Get-FileHash -LiteralPath $part.factory.path).Hash -ne $part.factory.sha256) { throw 'Factory revision changed.' }
                    New-Item -ItemType Directory -Path $folder -Force | Out-Null
                    Copy-Item -LiteralPath $part.factory.path -Destination $folder -Force
                    $folder = Join-Path $folder (Split-Path -Leaf (Split-Path -Parent $part.path))
                }
                New-Item -ItemType Directory -Path $folder -Force | Out-Null
                $copy = Join-Path $folder ([IO.Path]::GetFileName($part.path))
                if ($copy.Length -ge 260) { throw 'Use a shorter native-parts directory for Inventor.' }
                Copy-Item -LiteralPath $part.path -Destination $copy -Force
                $copy
            }
            $result.overlap = $tester.CheckPair($testingFiles[0], [double[]]$a.transform, $testingFiles[1], [double[]]$b.transform)
            if ($result.overlap -le 0.01) {
                $result.checkedOccurrences = @(for ($i=0; $i -lt 2; $i++) {
                    $part = $case.pair[$i]
                    $sha = (Get-FileHash -LiteralPath $testingFiles[$i]).Hash.ToLowerInvariant()
                    if ($sha -ne $part.sha256) { throw 'The tested part revision changed.' }
                    [ordered]@{sha256=$sha; transform=@(for ($j=0; $j -lt 16; $j++) {
                        if ($j -in 3,7,11) { $part.transform[$j] / 1000 } else { $part.transform[$j] }
                    })}
                })
                $result.layoutChecks = @(foreach ($layout in $case.variants) {
                    try {
                        $overlap = 0.0
                        foreach ($part in $layout.parts) {
                            if ((Get-FileHash -LiteralPath $part.path).Hash -ne $part.sha256) { throw 'Source revision changed.' }
                            $test = Join-Path $partsPath ('layout-' + $part.sha256.Substring(0,12) + '.ipt')
                            Copy-Item -LiteralPath $part.path -Destination $test -Force
                            $pose = [double[]]$part.transform
                            $overlap += $tester.CheckPair($testingFiles[0], [double[]]$a.transform, $test, $pose) +
                                $tester.CheckPair($testingFiles[1], [double[]]$b.transform, $test, $pose)
                            if ($overlap -gt 0.01) { break }
                        }
                        [ordered]@{ unit=$layout.unit; f=$layout.f; overlap=$overlap }
                    } catch { [ordered]@{unit=$layout.unit; error=$_.Exception.Message} }
                })
                if (!$ChecksOnly) {
                $folder = Join-Path $workPath 'native-wet-ends'
                New-Item -ItemType Directory -Path $folder -Force | Out-Null
                $file = Join-Path $folder ($id + '.iam')
                try {
                    $tester.SavePair($file, $testingFiles[0], [double[]]$a.transform, $testingFiles[1], [double[]]$b.transform)
                    $saved = $reader.Open($file)
                    try {
                        $result.occurrences = @(foreach ($occ in $saved.ComponentDefinition.Occurrences) {
                            $source = $occ.ReferencedDocumentDescriptor.FullDocumentName
                            if ($occ.ReferencedDocumentDescriptor.ReferenceMissing -or $source -notin $testingFiles) {
                                throw 'Missing or changed native reference.'
                            }
                            $matrix = $occ.Transformation
                            [ordered]@{sha256=(Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant()
                                transform=@(for ($r=1; $r -le 4; $r++) { for ($c=1; $c -le 4; $c++) {
                                    if ($r -le 3 -and $c -eq 4) { $matrix.Cell($r,$c) / 100 } else { $matrix.Cell($r,$c) }
                                } })}
                        })
                        $result.assembly = @{ file=[IO.Path]::GetFileName($file); sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant() }
                    } finally { $reader.Close() }
                } catch { $result.saveError = $_.Exception.Message }
                }
            }
        } catch { $result.error = $_.Exception.Message }
        if ($RetrySave) {
            for ($i=0; $i -lt $results.Count; $i++) {
                if ($results[$i].id -eq $id) { $results[$i] = $result; break }
            }
        } else { $results.Add($result) }
        ConvertTo-Json -InputObject $results.ToArray() -Depth 8 |
            Set-Content -LiteralPath $resultsFile -Encoding UTF8
        Write-Host "$id overlap=$($result.overlap) $($result.error) $($result.saveError)"
    }
} finally { if ($app) { $app.Quit() } }
