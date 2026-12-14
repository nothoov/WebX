# Offline WebView2 share tests using the cached SDK and synthetic responses.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
& "$PSScriptRoot\NativeDownloads.ps1" -CacheDir $CacheDir -GoFile
