param(
    [Parameter(Mandatory=$true)][string]$Library,
    [Parameter(Mandatory=$true)][string[]]$Assembly,
    [Parameter(Mandatory=$true)][string]$Output,
    [switch]$OriginalPumps
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Library).Path
$apprentice = New-Object -ComObject Inventor.ApprenticeServer
$pending = [Collections.Generic.Queue[string]]::new()
foreach ($file in $Assembly) { $pending.Enqueue($file) }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$result = [Collections.Generic.List[object]]::new()
while ($pending.Count) {
    $file = $pending.Dequeue()
    if (!$seen.Add($file)) { continue }
    $path = [IO.Path]::GetFullPath((Join-Path $root $file))
    if (!$path.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Not in library: $file" }
    $doc = $null
    $item = [ordered]@{ Assembly=$file; SourceSha256=(Get-FileHash -LiteralPath $path).Hash; Occurrences=@(); Error=$null }
    try {
        $doc = $apprentice.Open($path)
        $item.PartNumber = $doc.PropertySets.Item('{32853F0F-3444-11D1-9E93-0060B03C1CA6}').ItemByPropId(5).Value
        $item.Occurrences = @(foreach ($occ in $doc.ComponentDefinition.Occurrences) {
            $node = [ordered]@{ Name=$null; Suppressed=$false; SavedReference=$null; Source=$null; Transform=$null; Error=$null }
            try {
                $node.Name = $occ.Name
                $node.Suppressed = $occ.Suppressed
                if (!$node.Suppressed) {
                    $node.SavedReference = $occ.ReferencedDocumentDescriptor.FullDocumentName
                    $match = [regex]::Match($node.SavedReference, '\\SPCN-3D Library\\(.+?)(?:<[^<>]+>)?$', 'IgnoreCase')
                    if ($match.Success) {
                        $relative = $match.Groups[1].Value
                    } else {
                        $legacy = [regex]::Match($node.SavedReference, '\\1_SPDE-3D Library\\(.+?)(?:<[^<>]+>)?$', 'IgnoreCase')
                        if (!$legacy.Success) { throw 'The saved reference is outside the documented library.' }
                        $relative = 'SPDE-3D Library\1_SPDE-3D Library\' + $legacy.Groups[1].Value
                    }
                    if ($OriginalPumps -and $relative -match '^Pumps\\Z\\') {
                        $relative = 'Pumps0\Z\' + $relative.Substring(8)
                    }
                    $candidate = [IO.Path]::GetFullPath((Join-Path $root $relative))
                    if (!$candidate.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or
                        !(Test-Path -LiteralPath $candidate -PathType Leaf)) { throw "Missing exact reference: $candidate" }
                    $node.Source = $candidate.Substring($root.Length + 1)
                    $matrix = $occ.Transformation
                    $node.Transform = @(for ($r=1; $r -le 4; $r++) { for ($c=1; $c -le 4; $c++) {
                        if ($r -le 3 -and $c -eq 4) { $matrix.Cell($r,$c) / 100 } else { $matrix.Cell($r,$c) }
                    } })
                    if ($node.Source -match '\.iam$') { $pending.Enqueue($node.Source) }
                }
            } catch { $node.Error = $_.Exception.Message }
            $node
        })
    } catch { $item.Error = $_.Exception.Message }
    finally { if ($doc) { $apprentice.Close() } }
    $result.Add($item)
    Write-Host "$file $($item.Occurrences.Count) occurrences $($item.Error)"
}
ConvertTo-Json -InputObject $result.ToArray() -Depth 10 | Set-Content -LiteralPath $Output -Encoding UTF8
