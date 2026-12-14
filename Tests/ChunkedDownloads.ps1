# Opt-in local range tests. Reuse the offline test compiler and disposable directory.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
& "$PSScriptRoot\NativeDownloads.ps1" -CacheDir $CacheDir -Chunked
