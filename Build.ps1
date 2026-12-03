# Builds a self-contained single-file win-x64 EXE. Requires the free .NET 10 SDK: https://dotnet.microsoft.com/download
param([string]$Out = "publish")
$ErrorActionPreference = "Stop"
dotnet publish "$PSScriptRoot\src\PCControlCenter\PCControlCenter.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$PSScriptRoot\$Out"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Done: $PSScriptRoot\$Out\PCControlCenter.exe"
