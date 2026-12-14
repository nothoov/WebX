# Run the two zoom surfaces in an isolated browser, without loading external sites.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
& "$PSScriptRoot\NativeDownloads.ps1" -CacheDir $CacheDir -Zoom
