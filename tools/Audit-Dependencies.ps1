# Lists every NuGet package (incl. transitive) and scans source for keys/paid-service hints.
$root = Split-Path $PSScriptRoot -Parent
dotnet list "$root\src\PCControlCenter\PCControlCenter.csproj" package --include-transitive
$bad = Select-String -Path "$root\src\**\*.cs","$root\src\**\*.xaml" -Pattern 'api[_-]?key|license[_-]?key|subscription|stripe|paypal|WebView2|CefSharp|Electron' -SimpleMatch:$false -CaseSensitive:$false |
  Where-Object { $_.Line -notmatch 'No account|no license key|No API key|no API key|never' }
if ($bad) { $bad | ForEach-Object { "$($_.Path):$($_.LineNumber): $($_.Line.Trim())" }; Write-Warning "Review the lines above." } else { "Source scan: no API keys, license keys, subscriptions or web-view components found." }
