# Run after build.ps1 has cached the pinned SDK. No additional downloads.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$cache = (Get-Item -LiteralPath $CacheDir).FullName
$build = Get-Content -LiteralPath "$root\build.ps1" -Raw
$version = [regex]::Match($build, '(?m)^\$version = ''([0-9.]+)''').Groups[1].Value
$hash = [regex]::Match($build, '(?m)^\$sha = ''([0-9a-fA-F]{64})''').Groups[1].Value
$zip = Join-Path $cache "webview-$version.zip"
if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) {
    throw 'Run build.ps1 first to cache the pinned WebView2 SDK.'
}
$name = 'shortcuts-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $cache $name)).FullName
try {
    Expand-Archive -LiteralPath $zip -DestinationPath "$scratch\sdk"
    Copy-Item -LiteralPath "$scratch\sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $scratch
    Copy-Item -LiteralPath "$scratch\sdk\lib\net462\Microsoft.Web.WebView2.Core.dll" -Destination $scratch
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /codepage:65001 "/out:$scratch\Shortcuts.exe" /r:System.Web.Extensions.dll "/r:$scratch\Microsoft.Web.WebView2.Core.dll" "$PSScriptRoot\Shortcuts.cs"
    if ($LASTEXITCODE) { throw 'Shortcut test compilation failed.' }
    & "$scratch\Shortcuts.exe" "$root\UI"
    if ($LASTEXITCODE) { throw 'Shortcut tests failed.' }
} finally {
    if ((Split-Path -Parent $scratch) -ne $cache -or (Split-Path -Leaf $scratch) -ne $name) { throw 'Unexpected test directory.' }
    for ($attempt=0; $attempt -lt 20; $attempt++) {
        try { Remove-Item -LiteralPath $scratch -Recurse -Force; break }
        catch { if ($attempt -eq 19) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
