# Reuse the local SDK and isolated test compiler. The web page is synthetic.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
& "$PSScriptRoot\NativeDownloads.ps1" -CacheDir $CacheDir -YouTube
