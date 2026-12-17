# Builds a self-contained, single-file Windows x64 release of the overlay and zips it.
# Usage:  ./publish.ps1            (version defaults to 'dev')
#         ./publish.ps1 v0.1.0
param([string]$Version = "dev")

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

dotnet publish "$root/src/POE2Radar.Overlay/POE2Radar.Overlay.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -o "$root/publish"

# Belt-and-suspenders: never ship .pdb (they embed the build path / dev username).
Remove-Item "$root/publish/*.pdb" -Force -ErrorAction SilentlyContinue

Copy-Item "$root/README.md", "$root/LICENSE", "$root/Start-POE2Radar.cmd", "$root/Start-POE2Radar-CN.cmd" "$root/publish/" -Force
New-Item -ItemType Directory -Force -Path "$root/publish/tools/cn_driver" | Out-Null
Copy-Item "$root/tools/cn_bootstrap.py" "$root/publish/tools/" -Force
Copy-Item "$root/tools/cn_driver/ThrottleStop_signed.sys", "$root/tools/cn_driver/minidrv.sys" "$root/publish/tools/cn_driver/" -Force
$zip = "$root/POE2Radar-$Version-win-x64.zip"
$releaseFiles = @('POE2Radar.Overlay.exe', 'README.md', 'LICENSE', 'Start-POE2Radar.cmd', 'Start-POE2Radar-CN.cmd', 'tools') | ForEach-Object { Join-Path "$root/publish" $_ }
Compress-Archive -LiteralPath $releaseFiles -DestinationPath $zip -Force
Write-Host "Built: $zip"
