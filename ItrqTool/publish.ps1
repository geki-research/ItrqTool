#Requires -Version 5.1
<#
.SYNOPSIS
  Publishes ItrqTool for deployment.

.DESCRIPTION
  Produces a framework-dependent single-file build of ItrqTool.Presentation
  under publish/, stages appsettings.json alongside the exe, wipes the
  published workflows/ folder clean (developer-side workflows are reference
  only and never ship to end users), and copies README.html (quick start
  + task library, source publish-assets/README.html) for end users.

  The contents of publish/ are zip-ready for handoff to a user. The user
  extracts the zip and runs ItrqTool.exe directly.

.PARAMETER Configuration
  Build configuration. Defaults to Release. Pass Debug only for
  diagnostic purposes; never ship a Debug-config publish.

.EXAMPLE
  .\publish.ps1
  .\publish.ps1 -Configuration Release
#>

[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repoRoot = $PSScriptRoot
$publishDir = Join-Path $repoRoot 'publish'
$projectPath = Join-Path $repoRoot 'src\ItrqTool.Presentation\ItrqTool.Presentation.csproj'

Write-Host "Cleaning $publishDir" -ForegroundColor Cyan
if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir | Out-Null

Write-Host "Cleaning solution build outputs (bin/obj) before publish" -ForegroundColor Cyan
$slnPath = Join-Path $repoRoot 'ItrqTool.slnx'
& dotnet clean $slnPath --configuration $Configuration --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet clean failed with exit code $LASTEXITCODE"
}

Write-Host "Publishing $Configuration build of ItrqTool" -ForegroundColor Cyan
& dotnet publish $projectPath `
    --configuration $Configuration `
    --output $publishDir `
    --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Sanity check: the single-file exe must exist.
$exePath = Join-Path $publishDir 'ItrqTool.exe'
if (-not (Test-Path $exePath)) {
    throw "Expected $exePath was not produced by dotnet publish"
}

# Remove the .pdb if it ended up as a separate file (DebugType=embedded
# should prevent this, but guard against config drift).
Get-ChildItem -Path $publishDir -Filter '*.pdb' -File | ForEach-Object {
    Write-Warning "Removing unexpected separate PDB: $($_.Name)"
    Remove-Item $_.FullName -Force
}

# appsettings.json is copied by the csproj's <None Update="appsettings.json">
# rule, so it should already be in $publishDir. Verify.
$settingsPath = Join-Path $publishDir 'appsettings.json'
if (-not (Test-Path $settingsPath)) {
    throw "Expected $settingsPath in publish output - check the csproj copy rule"
}

# Verify every schemas/*.structure.json and configs/*.json present in publish output.
# A missing trusted-content asset is a deployment defect that must fail the publish
# immediately rather than surface as a runtime error during the user's manual run.
function Assert-ShippedClass([string]$className, [string]$repoSubdir, [string]$filter) {
    $repoFiles = Get-ChildItem (Join-Path $repoRoot $repoSubdir) -Filter $filter -File
    foreach ($f in $repoFiles) {
        $expected = Join-Path (Join-Path $publishDir $repoSubdir) $f.Name
        if (-not (Test-Path $expected)) {
            throw "Publish verification FAILED: missing $className asset '$($f.Name)' (expected at $expected)"
        }
    }
    Write-Host "  publish-verify: $className $($repoFiles.Count) asset(s) present" -ForegroundColor Green
}
Assert-ShippedClass 'schema' 'schemas' '*.structure.json'
Assert-ShippedClass 'config' 'configs' '*.json'

# Verify the produced single-file exe embeds the ClosedXML version pinned in
# ItrqTool.Infrastructure.csproj. A version-mismatched embed has previously
# caused a runtime-only crash for end users with no publish-time signal (see
# diagnostics/2026-07-02_175500_publish-closedxml-recon.md) - fail the publish
# immediately instead. The expected version is derived from the pin itself,
# never hardcoded here.
function Assert-ClosedXmlVersion {
    $csprojPath = Join-Path $repoRoot 'src\ItrqTool.Infrastructure\ItrqTool.Infrastructure.csproj'
    if (-not (Test-Path $csprojPath)) {
        throw "Publish verification FAILED: cannot derive expected ClosedXML version - csproj not found at $csprojPath"
    }
    $csprojContent = Get-Content -Path $csprojPath -Raw
    $match = [regex]::Match($csprojContent, '<PackageReference\s+Include="ClosedXML"\s+Version="([^"]+)"')
    if (-not $match.Success) {
        throw "Publish verification FAILED: could not find the ClosedXML PackageReference in $csprojPath - cannot derive expected version"
    }
    $expectedVersion = $match.Groups[1].Value
    $expectedMarker = "ClosedXML/$expectedVersion"

    $exeBytes = [System.IO.File]::ReadAllBytes($exePath)
    $exeText = [System.Text.Encoding]::GetEncoding(28591).GetString($exeBytes)

    if ($exeText.Contains($expectedMarker)) {
        Write-Host "  publish-verify: ClosedXML $expectedVersion embedded (marker '$expectedMarker' found)" -ForegroundColor Green
        return
    }

    $wrongVersionMatch = [regex]::Match($exeText, 'ClosedXML/(\d+\.\d+\.\d+(?:[.\-][0-9A-Za-z]+)*)')
    if ($wrongVersionMatch.Success) {
        throw "Publish verification FAILED: expected embedded ClosedXML version $expectedVersion (marker '$expectedMarker') but the published bundle embeds '$($wrongVersionMatch.Value)' instead - it does not match the pin in ItrqTool.Infrastructure.csproj"
    }
    throw "Publish verification FAILED: expected embedded ClosedXML version $expectedVersion (marker '$expectedMarker') was not found anywhere in $exePath"
}
Assert-ClosedXmlVersion

# Same technique and rationale as Assert-ClosedXmlVersion above, applied to the
# other NuGet-sourced assembly ItrqTool.Infrastructure depends on for Excel I/O.
function Assert-OpenXmlVersion {
    $csprojPath = Join-Path $repoRoot 'src\ItrqTool.Infrastructure\ItrqTool.Infrastructure.csproj'
    if (-not (Test-Path $csprojPath)) {
        throw "Publish verification FAILED: cannot derive expected DocumentFormat.OpenXml version - csproj not found at $csprojPath"
    }
    $csprojContent = Get-Content -Path $csprojPath -Raw
    $match = [regex]::Match($csprojContent, '<PackageReference\s+Include="DocumentFormat\.OpenXml"\s+Version="([^"]+)"')
    if (-not $match.Success) {
        throw "Publish verification FAILED: could not find the DocumentFormat.OpenXml PackageReference in $csprojPath - cannot derive expected version"
    }
    $expectedVersion = $match.Groups[1].Value
    $expectedMarker = "DocumentFormat.OpenXml/$expectedVersion"

    $exeBytes = [System.IO.File]::ReadAllBytes($exePath)
    $exeText = [System.Text.Encoding]::GetEncoding(28591).GetString($exeBytes)

    if ($exeText.Contains($expectedMarker)) {
        Write-Host "  publish-verify: DocumentFormat.OpenXml $expectedVersion embedded (marker '$expectedMarker' found)" -ForegroundColor Green
        return
    }

    $wrongVersionMatch = [regex]::Match($exeText, 'DocumentFormat\.OpenXml/(\d+\.\d+\.\d+(?:[.\-][0-9A-Za-z]+)*)')
    if ($wrongVersionMatch.Success) {
        throw "Publish verification FAILED: expected embedded DocumentFormat.OpenXml version $expectedVersion (marker '$expectedMarker') but the published bundle embeds '$($wrongVersionMatch.Value)' instead - it does not match the pin in ItrqTool.Infrastructure.csproj"
    }
    throw "Publish verification FAILED: expected embedded DocumentFormat.OpenXml version $expectedVersion (marker '$expectedMarker') was not found anywhere in $exePath"
}
Assert-OpenXmlVersion

# Workflows: the csproj currently copies them into the BUILD output. They
# also need to be in the PUBLISH output. The existing <None> rule should
# handle this, but verify and stage manually if missing.
$publishWorkflowsDir = Join-Path $publishDir 'workflows'
if (-not (Test-Path $publishWorkflowsDir)) {
    Write-Host "Staging /workflows into publish output" -ForegroundColor Cyan
    $sourceWorkflowsDir = Join-Path $repoRoot 'workflows'
    if (-not (Test-Path $sourceWorkflowsDir)) {
        throw "Source /workflows directory not found at $sourceWorkflowsDir"
    }
    Copy-Item -Path $sourceWorkflowsDir -Destination $publishDir -Recurse
}

# Strip all content from the published workflows folder.
# The workflows shipped in /workflows are developer-side references only;
# deployed users start with an empty workflows/ and receive real workflow
# JSON files separately from the developer.
if (Test-Path $publishWorkflowsDir) {
    Remove-Item -Path (Join-Path $publishWorkflowsDir '*') -Recurse -Force -ErrorAction SilentlyContinue
}

# Remove templates/ from publish output — it is an authoring-time artifact only
# (the proprietary auditor template file) and must not ship to end users.
$publishTemplates = Join-Path $publishDir 'templates'
if (Test-Path $publishTemplates) { Remove-Item $publishTemplates -Recurse -Force }

# Ship README.html for end users: quick start, workflow format and the task library.
# The source is publish-assets/README.html (kept in step with the task classes by
# ItrqTool.Integration.Tests/PublishAssets/ReadmeTaskLibraryTests.cs). A missing source
# is a deployment defect and fails the publish.
$readmeSource = Join-Path $repoRoot 'publish-assets\README.html'
if (-not (Test-Path $readmeSource)) {
    throw "Publish verification FAILED: README source not found at $readmeSource"
}
Copy-Item -Path $readmeSource -Destination (Join-Path $publishDir 'README.html') -Force
$legacyReadme = Join-Path $publishDir 'README.txt'
if (Test-Path $legacyReadme) { Remove-Item $legacyReadme -Force }
Write-Host "  publish-verify: README.html staged" -ForegroundColor Green

$sizeMB = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
Write-Host ""
Write-Host "Publish complete." -ForegroundColor Green
Write-Host "  Output: $publishDir"
Write-Host "  ItrqTool.exe: $sizeMB MB"
Write-Host ""
Write-Host "To deploy: zip the contents of $publishDir and hand to the user."
