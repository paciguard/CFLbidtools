param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$Output,
    [string[]]$Drawings = @('0204654071','0204650860')
)
$ErrorActionPreference = 'Stop'
$rootPath = (Resolve-Path -LiteralPath $Root).Path
$app = [Runtime.InteropServices.Marshal]::GetActiveObject('Inventor.Application')
$interop = 'C:/Program Files/Autodesk/Inventor 2022/Bin/Public Assemblies/Autodesk.Inventor.Interop.dll'
$enum = [Reflection.Assembly]::LoadFrom($interop).GetType('Inventor.ObjectTypeEnum')
function TryRead([scriptblock]$expression) { try { & $expression } catch { $null } }
function Kind($code) { if ($null -ne $code) { [Enum]::GetName($enum, [int]$code) } }
$verified = [Collections.Generic.List[object]]::new()
foreach ($doc in $app.Documents) {
    if ($doc.FullFileName -notmatch '\\Pumps0\\Z\\(Volute Casing|Casing Cover|Bearing Frame Assemblies\\Parts)\\([^\\]+\.ipt)$') { continue }
    $relative = $matches[1] + '\' + $matches[2]
    $local = Join-Path $rootPath $relative
    if (!(Test-Path -LiteralPath $local -PathType Leaf)) { continue }
    $hash = (Get-FileHash -LiteralPath $local).Hash
    if ($hash -ne (Get-FileHash -LiteralPath $doc.FullFileName).Hash) { continue }
    $part = $doc.ComponentDefinition
    if (!$part.IsiPartFactory) { continue }
    $factory = $part.iPartFactory
    Write-Host "Reading $relative"
    $features = @(foreach ($feature in $part.Features) {
        [ordered]@{name=$feature.Name; type=(Kind $feature.Type); suppressed=$feature.Suppressed;
            parameters=@(TryRead { foreach ($p in $feature.Parameters) { $p.Name } })}
    })
    $parameters = @(foreach ($parameter in $part.Parameters) {
        [ordered]@{name=$parameter.Name; expression=$parameter.Expression; units=$parameter.Units}
    })
    $columns = @(foreach ($column in $factory.TableColumns) {
        $linked = TryRead {$column.ReferencedObject}
        [ordered]@{index=$column.Index; display=$column.DisplayHeading; heading=$column.Heading;
            key=$column.Key; object=(TryRead {$linked.Name}); type=(TryRead {Kind $linked.Type});
            propertyId=(TryRead {$linked.PropId}); propertySet=(TryRead {$linked.Parent.InternalName})}
    })
    $memberRows = @(foreach ($row in $factory.TableRows) {
        $file = $row.PartName
        $sample = @($Drawings | Where-Object {$file.Contains($_)}).Count -gt 0
        $values = $null
        if ($sample) {
            $values = New-Object object[] $columns.Count
            for ($i=1; $i -le $columns.Count; $i++) { $values[$i-1] = TryRead {$row.Item($i).Value} }
        }
        [ordered]@{tableRow=$row.Index+1; name=$row.MemberName; file=$file; selectedValues=$values}
    })
    $verified.Add([ordered]@{factory=$relative; sha256=$hash.ToLowerInvariant(); unsaved=$doc.Dirty;
        defaultMember=$factory.DefaultRow.MemberName; features=$features; parameters=$parameters;
        columns=$columns; rows=$memberRows})
    ConvertTo-Json -InputObject $verified.ToArray() -Depth 10 -Compress |
        Set-Content -LiteralPath $Output -Encoding UTF8
    Write-Host "$relative : $($features.Count) features, $($parameters.Count) parameters, $($memberRows.Count) rows"
}
if (!$verified.Count) { throw 'No matching original factory is open in Inventor.' }
