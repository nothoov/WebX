# Offline Windows smoke test. Run build.ps1 once to populate the SDK cache.
param([string]$CacheDir = "$PSScriptRoot\..\.build")
$ErrorActionPreference = 'Stop'
$cache = (Get-Item -LiteralPath $CacheDir).FullName
$build = Get-Content -LiteralPath "$PSScriptRoot\..\build.ps1" -Raw
$version = [regex]::Match($build, '(?m)^\$version = ''([0-9.]+)''').Groups[1].Value
$hash = [regex]::Match($build, '(?m)^\$sha = ''([0-9a-fA-F]{64})''').Groups[1].Value
$zip = Join-Path $cache "webview-$version.zip"
if (!(Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) {
    throw 'Run build.ps1 first to cache the pinned WebView2 SDK.'
}

$name = 'extensions-' + [Guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $cache $name)).FullName
try {
    Expand-Archive -LiteralPath $zip -DestinationPath "$scratch\sdk"
    Copy-Item -LiteralPath "$scratch\sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $scratch
    $exe = "$scratch\ExtensionSmoke.exe"
    $refs = foreach ($dll in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms') {
        Copy-Item -LiteralPath "$scratch\sdk\lib\net462\$dll.dll" -Destination $scratch
        "/r:$scratch\$dll.dll"
    }
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$exe" @refs "$PSScriptRoot\ExtensionSmoke.cs"
    if ($LASTEXITCODE) { throw 'Extension smoke test compilation failed.' }
    foreach ($phase in 'install','restart') {
        & $exe $phase
        if ($LASTEXITCODE) { throw "Extension smoke test failed during $phase." }
    }
} finally {
    if ((Split-Path -Parent $scratch) -ne $cache -or (Split-Path -Leaf $scratch) -ne $name) { throw 'Unexpected test directory.' }
    for ($attempt=0; $attempt -lt 20; $attempt++) {
        try { Remove-Item -LiteralPath $scratch -Recurse -Force; break }
        catch { if ($attempt -eq 19) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
