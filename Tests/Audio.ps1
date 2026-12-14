# -MiniPlayer briefly opens and closes native picture-in-picture with a muted test clip.
param([string]$CacheDir = "$PSScriptRoot\..\.build", [switch]$MiniPlayer)
$previous = $env:WEBX_TEST_PIP
try {
    $env:WEBX_TEST_PIP = if ($MiniPlayer) { '1' } else { '0' }
    & "$PSScriptRoot\NativeDownloads.ps1" -CacheDir $CacheDir -Audio
} finally {
    $env:WEBX_TEST_PIP = $previous
}
