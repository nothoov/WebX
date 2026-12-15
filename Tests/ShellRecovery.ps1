# Offline regression. Run build.ps1 first for the pinned SDK cache.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
$ErrorActionPreference = 'Stop'
$cache = (Get-Item -LiteralPath $CacheDir).FullName
$root = (Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$build = Get-Content -LiteralPath "$root\build.ps1" -Raw
$version = [regex]::Match($build, '(?m)^\$version = ''([0-9.]+)''').Groups[1].Value
$hash = [regex]::Match($build, '(?m)^\$sha = ''([0-9a-fA-F]{64})''').Groups[1].Value
$zip = Join-Path $cache "webview-$version.zip"
if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) {
    throw 'Run build.ps1 to cache the pinned WebView2 SDK.'
}
$name = 'shell-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $cache $name)).FullName
Push-Location -LiteralPath $root
try {
    Expand-Archive -LiteralPath $zip -DestinationPath "$scratch\sdk"
    Copy-Item -LiteralPath "$scratch\sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $scratch
    # Exercise Browser.Serve and the normal ready handshake without triggering
    # UI update checks, imports, or any other calls outside this test.
    '<!doctype html><script src="/shell.js"></script>' | Set-Content -LiteralPath "$scratch\index.html" -Encoding ASCII
    @'
window.chrome.webview.addEventListener('message', e => {
    if(e.data.kind==='state') window.state=e.data;
});
window.chrome.webview.postMessage({cmd:'ready',index:0});
'@ | Set-Content -LiteralPath "$scratch\shell.js" -Encoding ASCII
    $argsList = @('/nologo','/platform:x64','/codepage:65001','/main:WebX.Browser',"/out:$scratch\ShellRecovery.exe",
        '/r:System.Web.Extensions.dll','/r:System.Net.Http.dll','/r:System.Security.dll',
        '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',
        "/resource:$scratch\index.html,index.html","/resource:$scratch\shell.js,shell.js",
        '/resource:YouTubePlayer.js,guard.youtube','/resource:GuardCosmetics.js,guard.cosmetics',
        '/resource:MiniMedia.js,music','/resource:Art\WebX.ico,icon','/resource:Rules\normal.txt.gz,rules',
        '/resource:VideoResume.js,video.resume','/resource:FillLogin.js,login.fill',
        '/resource:Audio.js,booster','/resource:Playback.js,playback')
    foreach ($dll in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms') {
        Copy-Item -LiteralPath "$scratch\sdk\lib\net462\$dll.dll" -Destination $scratch
        $argsList += "/r:$scratch\$dll.dll"
    }
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @argsList '*.cs' 'Tests\ShellRecovery.cs'
    if ($LASTEXITCODE) { throw 'Shell recovery test compilation failed.' }
    & "$scratch\ShellRecovery.exe"
    if ($LASTEXITCODE) { throw "Shell recovery test failed with code $LASTEXITCODE." }
} finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ($resolved -ne $scratch -or (Split-Path -Parent $resolved) -ne $cache -or (Split-Path -Leaf $resolved) -ne $name -or
        ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected test directory.'
    }
    for ($attempt=0; $attempt -lt 30; $attempt++) {
        try { Remove-Item -LiteralPath $resolved -Recurse -Force; break }
        catch { if ($attempt -eq 29) { throw }; Start-Sleep -Milliseconds 250 }
    }
}
