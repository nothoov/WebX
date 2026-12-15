# Opt in on Windows after build.ps1 has populated its cache. No SDK download.
# .\Tests\NativeDownloads.ps1 [-CacheDir <build.ps1 cache>]
param([string]$CacheDir = "$PSScriptRoot\..\.build", [switch]$Chunked, [switch]$Queue, [switch]$GoFile, [switch]$YouTube, [switch]$Zoom, [switch]$Audio, [switch]$Media, [switch]$VideoResume, [switch]$Logins, [switch]$NavigationHistory, [switch]$Reader, [switch]$BrowserTools)
$ErrorActionPreference = 'Stop'
$suite = if ($BrowserTools) { 'BrowserTools' } elseif ($Reader) { 'Reader' } elseif ($NavigationHistory) { 'NavigationHistory' } elseif ($VideoResume) { 'VideoResume' } elseif ($Logins) { 'Logins' } elseif ($Chunked) { 'ChunkedDownloads' } elseif ($Queue) { 'DownloadQueueTests' } elseif ($GoFile) { 'GoFileDownloads' } elseif ($YouTube) { 'YouTubeGuard' } elseif ($Zoom) { 'Zoom' } elseif ($Audio) { 'Audio' } elseif ($Media) { 'Media' } else { 'NativeDownloads' }
$root = (Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$cache = (Get-Item -LiteralPath $CacheDir).FullName
$build = Get-Content -LiteralPath "$root\build.ps1" -Raw
$version = [regex]::Match($build, '(?m)^\$version = ''([0-9.]+)''').Groups[1].Value
$hash = [regex]::Match($build, '(?m)^\$sha = ''([0-9a-fA-F]{64})''').Groups[1].Value
$zip = Join-Path $cache "webview-$version.zip"
if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) {
    throw 'Run build.ps1 first to cache the pinned WebView2 SDK.'
}

$name = 'native-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $cache $name)).FullName
Push-Location -LiteralPath $root
try {
    Expand-Archive -LiteralPath $zip -DestinationPath "$scratch\sdk"
    Copy-Item -LiteralPath "$scratch\sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $scratch
    $argsList = @('/nologo','/platform:x64','/codepage:65001','/main:WebX.Browser',"/out:$scratch\$suite.exe",
        '/r:System.Web.Extensions.dll','/r:System.Net.Http.dll','/r:System.Security.dll','/resource:YouTubePlayer.js,guard.youtube',
        '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/resource:MiniMedia.js,music',
        '/resource:Art\WebX.ico,icon','/resource:Rules\normal.txt.gz,rules','/resource:VideoResume.js,video.resume','/resource:FillLogin.js,login.fill','/resource:Audio.js,booster','/resource:Playback.js,playback')
    if ($BrowserTools) { $argsList += '/resource:Cinema.js,cinema' }
    if ($Reader) { $argsList += '/resource:Reader.js,reader' }
    if ($Zoom) {
        $argsList += '/resource:Art\dusk.jpg,dusk.jpg'
        foreach ($file in Get-ChildItem -LiteralPath UI -File) { $argsList += "/resource:$($file.FullName),$($file.Name)" }
    }
    if ($YouTube) {
        if (!(Test-Path -LiteralPath "$cache\guard.dll.gz")) { throw 'Run build.ps1 to build WebX Guard first.' }
        $argsList += "/resource:$cache\guard.dll.gz,guard.dll.gz",'/resource:GuardCosmetics.js,guard.cosmetics'
        foreach ($asset in 'filters.txt.gz','trusted.txt.gz','resources.json.gz') {
            $argsList += "/resource:Rules\Guard\$asset,$asset"
        }
    }
    foreach ($dll in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms') {
        Copy-Item -LiteralPath "$scratch\sdk\lib\net462\$dll.dll" -Destination $scratch
        $argsList += "/r:$scratch\$dll.dll"
    }
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @argsList '*.cs' "Tests\$suite.cs"
    if ($LASTEXITCODE) { throw "$suite compilation failed." }
    & "$scratch\$suite.exe"
    if ($LASTEXITCODE) { throw "$suite failed." }
} finally {
    Pop-Location
    # WebView2 can hold profile files briefly after the test process exits.
    if ((Split-Path -Parent $scratch) -ne $cache -or (Split-Path -Leaf $scratch) -ne $name) { throw 'Unexpected test directory.' }
    for ($attempt=0; $attempt -lt 20; $attempt++) {
        try { Remove-Item -LiteralPath $scratch -Recurse -Force; break }
        catch { if ($attempt -eq 19) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
