param([switch]$ExportDeck)
$ErrorActionPreference = 'Stop'
$app = [Runtime.InteropServices.Marshal]::GetActiveObject('Inventor.Application')
if (!$app.Ready -or $app.Documents.Count) { throw 'No idle Inventor session available' }
$root = 'C:/Data/ORE/2009-7105/2009-7105_P5400'
$file = (Resolve-Path -LiteralPath "$root/2009-7105_P5400.ipj").Path
$manager = $app.DesignProjectManager
$project = @($manager.DesignProjects | Where-Object {$_.FullFileName -eq $file}) | Select-Object -First 1
if (!$project) { $project = $manager.DesignProjects.AddExisting($file) }
$project.Activate($false)
Write-Host "Active workspace: $($manager.ActiveDesignProject.WorkspacePath)"
$base = (Resolve-Path -LiteralPath "$root/Assemblies/Baseplate/Base Plate-ZA_10th_V0/Standard_ZA_10th_Baseplate.iam.iam").Path
$open = $app.TransientObjects.CreateNameValueMap()
$open.Add('SkipAllUnresolvedFiles',$true)
function TryRead([scriptblock]$read) { try { & $read } catch { $null } }
function Parameters($set) {
    foreach ($param in $set) {
        [ordered]@{ name=$param.Name; expression=$param.Expression; value=$param.Value; units=$param.Units }
    }
}
function Features($def) {
    foreach ($feature in $def.Features) {
        [ordered]@{ name=$feature.Name; type=$feature.Type; suppressed=$feature.Suppressed;
            health=$feature.HealthStatus; diameter=(TryRead {$feature.HoleDiameter.Expression});
            centerCount=(TryRead {$feature.HoleCenterPoints.Count});
            participants=@(TryRead { $feature.Participants | ForEach-Object Name });
            parameters=@(TryRead { Parameters $feature.Parameters }) }
    }
}
function Bodies($set) {
    foreach ($body in $set) {
        [ordered]@{ name=$body.Name; faces=$body.Faces.Count; solid=$body.IsSolid;
            cylinders=@(foreach ($face in $body.Faces) {
                if ($face.SurfaceType -eq 5891) {
                    $geom = $face.Geometry
                    [ordered]@{radiusMm=$geom.Radius*10;
                        pointMm=@(($geom.BasePoint.X*10),($geom.BasePoint.Y*10),($geom.BasePoint.Z*10));
                        axis=@($geom.AxisVector.X,$geom.AxisVector.Y,$geom.AxisVector.Z) }
                }
            }) }
    }
}
$doc = $null
try {
    Write-Host "Opening the baseplate without rebuilding or saving"
    $doc = $app.Documents.OpenWithOptions($base,$open,$false)
    Write-Host "Opened: $($doc.DisplayName)"
    $comp = $doc.ComponentDefinition
    $frameName = -join [char[]](0x5E95, 0x90E8, 0x6846, 0x67B6)
    $deckName = -join [char[]](0x96C6, 0x6DB2, 0x677F)
    $frame = @($comp.Occurrences | Where-Object {$_.Name -like ($frameName + ':*')})[0]
    if (!$frame) { throw 'Archive bottom frame not found' }
    $deck = @($frame.SubOccurrences | Where-Object {$_.Name -like ($deckName + ':*')})[0]
    if (!$deck) { throw 'Archive drip deck not found' }
    $def = $deck.Definition
    $report = [ordered]@{
        source=$doc.FullFileName
        workspace=$manager.ActiveDesignProject.WorkspacePath
        project=$manager.ActiveDesignProject.FullFileName
        assemblyFeatures=@(Features $comp)
        frameFeatures=@(Features $frame.Definition)
        assemblyTables=@(TryRead {$comp.Parameters.ParameterTables | ForEach-Object FileName})
        deckSource=$def.Document.FullFileName
        deckFeatures=@(Features $def)
        deckTables=@(TryRead {$def.Parameters.ParameterTables | ForEach-Object FileName})
        deckParameters=@(Parameters $def.Parameters)
        occurrenceBodies=@(Bodies $deck.SurfaceBodies)
        partBodies=@(Bodies $def.SurfaceBodies)
    }
    $out = (New-Item -ItemType Directory -Force -Path 'artifacts/baseplate-study').FullName
    ConvertTo-Json -InputObject $report -Depth 13 | Set-Content -LiteralPath (Join-Path $out 'p5400-cad.json') -Encoding UTF8
    "Assembly features=$($report.assemblyFeatures.Count); deck features=$($report.deckFeatures.Count); occurrence bodies=$($report.occurrenceBodies.Count)"
    if ($ExportDeck) {
        $interop = 'C:/Program Files/Autodesk/Inventor 2022/Bin/Public Assemblies/Autodesk.Inventor.Interop.dll'
        [void][Reflection.Assembly]::LoadFrom($interop)
        $code = (Resolve-Path -LiteralPath 'deploy/Pump3D/Export-AssembledDeck.cs').Path
        Add-Type -Path $code -ReferencedAssemblies $interop
        [ExportAssembledDeck]::Export($app, $deck, (Join-Path $out 'p5400-deck-with-openings.obj'))
    }
} finally {
    if ($doc -and $doc.FullFileName -eq $base) { $doc.Close($true) }
}
