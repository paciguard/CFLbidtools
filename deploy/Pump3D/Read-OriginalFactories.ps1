param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$Output
)
$ErrorActionPreference = 'Stop'
$server = New-Object -ComObject Inventor.ApprenticeServer
$files = @(foreach ($folder in 'Volute Casing','Casing Cover','Bearing Frame Assemblies/Parts','Z_Bearing Bracket') {
    Get-ChildItem -LiteralPath (Join-Path $Root $folder) -Filter '*.ipt' -File |
        Where-Object { $_.BaseName -notmatch '\[' }
})
$results = [System.Collections.Generic.List[object]]::new()
foreach ($file in $files) {
    $source = $file.FullName.Substring($Root.TrimEnd('\').Length + 1)
    try {
        $doc = $server.Open($file.FullName)
        if (!$doc.ComponentDefinition.IsiPartFactory) { continue }
        $factory = $doc.ComponentDefinition.iPartFactory
        $number = 1
        $members = @(foreach ($row in $factory.TableRows) {
            $number++
            [ordered]@{name=$row.MemberName; file=$row.PartName; tableRow=$number}
        })
        $results.Add([ordered]@{
            source=$source; revision=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
            members=$members
        })
        Write-Host "$source : $($members.Count) members"
    } catch { Write-Warning ("$source : " + $_.Exception.Message) }
    finally { $server.Close() }
}
ConvertTo-Json -InputObject $results.ToArray() -Depth 8 -Compress |
    Set-Content -LiteralPath $Output -Encoding UTF8
