param(
    [Parameter(Mandatory=$true)][string]$Assembly,
    [Parameter(Mandatory=$true)][string]$Workbook,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Interop = 'C:/Program Files/SOLIDWORKS Corp/SOLIDWORKS/SolidWorks.Interop.sldworks.dll'
)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath $Assembly).Path
$table=(Resolve-Path -LiteralPath $Workbook).Path
if ($source -notmatch '\.sldasm$' -or $table -notmatch '\.xlsx$') { throw 'Expected a SolidWorks assembly and XLSX parameter table.' }
$dir=(New-Item -ItemType Directory -Force -Path $Output).FullName
$sha=(Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant()
$tableSha=(Get-FileHash -LiteralPath $table).Hash.ToLowerInvariant()
[void][Reflection.Assembly]::LoadFrom($Interop)
Add-Type -Path (Join-Path $PSScriptRoot 'Read-SolidWorksBaseplate.cs') -ReferencedAssemblies $Interop
$info=[ReadSolidWorksBaseplate]::Export($source,$dir)
if ((Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant() -ne $sha -or
    (Get-FileHash -LiteralPath $table).Hash.ToLowerInvariant() -ne $tableSha) { throw 'Source revision changed.' }
$info['source']=$source
$info['assemblySha256']=$sha
$info['workbook']=$table
$info['workbookSha256']=$tableSha
ConvertTo-Json -InputObject $info -Depth 10 | Set-Content -LiteralPath (Join-Path $dir 'solidworks-assembly.json') -Encoding UTF8
"$($info['placements'].Count) saved visible solid occurrences; $($info['unresolved'].Count) could not be exported."
if ($info['unresolved'].Count) { $info['unresolved'] }
