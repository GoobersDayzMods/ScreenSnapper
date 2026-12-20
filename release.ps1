# Publishes a new version for everyone:  powershell -ExecutionPolicy Bypass -File release.ps1 "What changed"
# 1. Raise Version in src\Installer.cs first (e.g. 1.1.0 -> 1.2.0).
# 2. Run this script. It builds, commits, tags and creates a GitHub release with ScreenSnapper.exe attached.
#    Every installed copy then offers the update (Check for updates, or automatically at start).
param([string]$Notes = "")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$m = Select-String -Path src\Installer.cs -Pattern 'public const string Version = "([0-9.]+)"'
if (-not $m) { throw "Version not found in src\Installer.cs" }
$ver = $m.Matches[0].Groups[1].Value
$tag = "v$ver"
if (git tag --list $tag) { throw "Tag $tag already exists. Raise Version in src\Installer.cs first." }
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
git add -A
git commit -m "Screen Snapper $ver" 2>$null
git tag $tag
git push origin HEAD --tags
if ([string]::IsNullOrWhiteSpace($Notes)) { $Notes = "Screen Snapper $ver" }
gh release create $tag dist\ScreenSnapper.exe --title "Screen Snapper $ver" --notes $Notes
Write-Host "Released $tag"
