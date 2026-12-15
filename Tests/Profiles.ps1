# Offline profile and app checks using the same WebView2 SDK as build.ps1.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
$ErrorActionPreference = 'Stop'
$cache = (Get-Item -LiteralPath $CacheDir).FullName
$root = (Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$build = Get-Content -LiteralPath "$root\build.ps1" -Raw
$version = [regex]::Match($build, '(?m)^\$version = ''([0-9.]+)''').Groups[1].Value
$hash = [regex]::Match($build, '(?m)^\$sha = ''([0-9a-fA-F]{64})''').Groups[1].Value
$zip = Join-Path $cache "webview-$version.zip"
if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) {
    throw 'Run build.ps1 first to cache the pinned WebView2 SDK.'
}
$name = 'profiles-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $cache $name)).FullName
Push-Location -LiteralPath $root
try {
    $options = @('/nologo','/platform:x64','/codepage:65001','/main:WebX.Browser',"/out:$scratch\Profiles.exe",
        '/r:System.Web.Extensions.dll','/r:System.Net.Http.dll','/r:System.Security.dll',
        '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/resource:Art\WebX.ico,icon')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $sdk = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($sdk.GetEntry("runtimes/win-x64/native/WebView2Loader.dll"),"$scratch\WebView2Loader.dll")
        foreach ($dll in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($sdk.GetEntry("lib/net462/$dll.dll"),"$scratch\$dll.dll")
            $options += "/r:$scratch\$dll.dll"
        }
    } finally { $sdk.Dispose() }
    $options += '/resource:Art\dusk.jpg,dusk.jpg','/resource:Rules\normal.txt.gz,rules','/resource:YouTubePlayer.js,guard.youtube','/resource:GuardCosmetics.js,guard.cosmetics'
    foreach ($file in Get-ChildItem -LiteralPath UI -File) { $options += "/resource:$($file.FullName),$($file.Name)" }
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @options '*.cs' 'Tests\Profiles.cs'
    if ($LASTEXITCODE) { throw 'Profile test compilation failed.' }
    & "$scratch\Profiles.exe"
    if ($LASTEXITCODE) { throw 'Profile tests failed.' }
} finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ($resolved -ne $scratch -or (Split-Path -Parent $resolved) -ne $cache -or (Split-Path -Leaf $resolved) -ne $name -or
        ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected test directory.'
    }
    for ($attempt=0; $attempt -lt 60; $attempt++) {
        try { Remove-Item -LiteralPath $resolved -Recurse -Force; break }
        catch { if ($attempt -eq 59) { throw }; Start-Sleep -Milliseconds 250 }
    }
}
