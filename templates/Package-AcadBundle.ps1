# AcadBridgeKit packaging helper. Dot-source it from a product's build.ps1:
#
#   . (Join-Path $KitRoot "templates\Package-AcadBundle.ps1")
#   New-AcadBundle -OutputRoot $SolutionRoot -BundleDir $BundleDir -ProjectDir $ProjectDir `
#       -Configuration $Configuration -UiExecutable $RustUi -Eras $Eras `
#       -ManifestPath (Join-Path $DistDir "PackageContents.xml") -IconPath $IconPath
#
# It copies each era's DLLs (plus the product's Rust window exe) into
# <BundleDir>\Contents\<R24|R25|R26>, then the manifest and icon beside it. It
# does nothing else: the product still owns the version, restore, build, tests
# and installer steps.

function New-AcadBundle
{
    param(
        [Parameter(Mandatory = $true)][string]$BundleDir,
        [Parameter(Mandatory = $true)][string]$ProjectDir,
        [Parameter(Mandatory = $true)][string]$Configuration,
        [Parameter(Mandatory = $true)][string]$UiExecutable,
        [Parameter(Mandatory = $true)][hashtable[]]$Eras,
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [Parameter(Mandatory = $true)][string]$IconPath
    )

    if (Test-Path $BundleDir)
    {
        Remove-Item -Path $BundleDir -Recurse -Force
    }

    foreach ($Era in $Eras)
    {
        $OutputDir = Join-Path $ProjectDir "bin\$Configuration\$($Era.Tfm)"
        $TargetDir = Join-Path $BundleDir "Contents\$($Era.Folder)"
        New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

        # Everything in the output dir ships: the AutoCAD reference assemblies are
        # ExcludeAssets=runtime, so they never land here.
        Copy-Item -Path (Join-Path $OutputDir "*.dll") -Destination $TargetDir

        if (-not (Test-Path $UiExecutable))
        {
            throw "Rust window was not built: $UiExecutable"
        }
        Copy-Item -LiteralPath $UiExecutable -Destination (Join-Path $TargetDir (Split-Path -Leaf $UiExecutable))
    }

    Copy-Item -Path $ManifestPath -Destination $BundleDir
    Copy-Item -Path $IconPath -Destination $BundleDir
}
