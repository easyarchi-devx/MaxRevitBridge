# Build (and optionally install) the Revit add-in.
#   .\build.ps1                        -> builds Revit 2022, 2023, 2024
#   .\build.ps1 -Versions 2024 -Install -> builds 2024 and copies it into %APPDATA%\Autodesk\Revit\Addins\2024
# Needs the .NET SDK 8 (https://dotnet.microsoft.com/download). Revit itself is not needed to compile.
param(
    [int[]]$Versions = @(2022, 2023, 2024),
    [switch]$Install
)

$root = $PSScriptRoot
$proj = Join-Path $root "RevitAddin\MaxRevitBridge.csproj"
$tmpl = Join-Path $root "RevitAddin\MaxRevitBridge.addin.template"

foreach ($v in $Versions) {
    Write-Host "=== Revit $v ===" -ForegroundColor Cyan
    Remove-Item (Join-Path $root "RevitAddin\obj") -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $root "RevitAddin\bin") -Recurse -Force -ErrorAction SilentlyContinue

    $dist = Join-Path $root "dist\$v"
    $out  = Join-Path $dist "MaxRevitBridge"
    New-Item -ItemType Directory -Force $out | Out-Null

    dotnet build $proj -c Release -p:RevitVersion=$v -o $out
    if ($LASTEXITCODE -ne 0) { Write-Warning "Build failed for Revit $v"; continue }

    Copy-Item $tmpl (Join-Path $dist "MaxRevitBridge.addin") -Force

    if ($Install) {
        $dst = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$v"
        New-Item -ItemType Directory -Force $dst | Out-Null
        Copy-Item (Join-Path $dist "*") $dst -Recurse -Force
        Write-Host "Installed to $dst" -ForegroundColor Green
    }
}
Write-Host "Done. Output is in the 'dist' folder." -ForegroundColor Green
