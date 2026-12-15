param([string]$OutDir = "$PSScriptRoot\dist", [string]$CacheDir = "$PSScriptRoot\.build", [switch]$Test)
$ErrorActionPreference = 'Stop'
$version = '1.0.4370.26'
$sha = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$OutDir = [IO.Path]::GetFullPath($OutDir)
$CacheDir = [IO.Path]::GetFullPath($CacheDir)
New-Item -ItemType Directory -Force -Path $OutDir,$CacheDir | Out-Null
$zip = Join-Path $CacheDir "webview-$version.zip"
$sdk = Join-Path $CacheDir "sdk-$version"
if (!(Test-Path -LiteralPath $zip)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $sha) { throw 'WebView2 SDK hash mismatch.' }
Expand-Archive -LiteralPath $zip -DestinationPath $sdk -Force
Push-Location -LiteralPath $PSScriptRoot
try {
    # Build the pinned x64 engine from source. Embed the result so a portable
    # installation and the single-executable updater use the same library.
    $native = Join-Path $CacheDir 'guard-target'
    $cargo = (Get-Command cargo.exe -ErrorAction Stop).Source
    $hostTriple = (& rustc.exe -vV | Select-String '^host: ').Line
    if ($hostTriple -notmatch '^host: x86_64-pc-windows-(gnu|msvc)$') { throw 'Build with x64 Rust for Windows.' }
    $rustArgs = @('--manifest-path','GuardEngine\Cargo.toml','--locked','--release','--target-dir',$native)
    & $cargo build @rustArgs
    if ($LASTEXITCODE) { throw 'Guard engine compilation failed.' }
    if ($Test) {
        & $cargo test @rustArgs
        if ($LASTEXITCODE) { throw 'Guard engine checks failed.' }
    }
    $packed = Join-Path $CacheDir 'guard.dll.gz'
    $dllFile = [IO.File]::OpenRead("$native\release\webx_guard.dll")
    try {
        $outStream = [IO.File]::Create($packed)
        try {
            $gzip = [IO.Compression.GZipStream]::new($outStream,[IO.Compression.CompressionLevel]::Optimal)
            try { $dllFile.CopyTo($gzip) } finally { $gzip.Dispose() }
        } finally { $outStream.Dispose() }
    } finally { $dllFile.Dispose() }
    $options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/target:winexe',"/out:$OutDir\WebX.exe",
        '/win32icon:Art\WebX.ico','/win32manifest:WebX.manifest','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll',
        '/r:System.Security.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',
        '/resource:VideoResume.js,video.resume','/resource:FillLogin.js,login.fill','/resource:ExtensionTarget.js,extension.target','/resource:Reader.js,reader','/resource:Cinema.js,cinema',
        '/resource:Audio.js,booster','/resource:Playback.js,playback','/resource:MiniMedia.js,music','/resource:Rules\normal.txt.gz,rules','/resource:Art\dusk.jpg,dusk.jpg','/resource:Art\WebX.ico,icon',
        "/resource:$packed,guard.dll.gz",'/resource:GuardCosmetics.js,guard.cosmetics','/resource:YouTubePlayer.js,guard.youtube',
        "/resource:$sdk\runtimes\win-x64\native\WebView2Loader.dll,loader")
    foreach ($asset in 'filters.txt.gz','trusted.txt.gz','resources.json.gz') {
        $options += "/resource:Rules\Guard\$asset,$asset"
    }
    foreach ($dll in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms') {
        $options += "/r:$sdk\lib\net462\$dll.dll"
        $options += "/resource:$sdk\lib\net462\$dll.dll,$dll"
    }
    foreach ($file in Get-ChildItem -LiteralPath UI -File) { $options += "/resource:$($file.FullName),$($file.Name)" }
    $notices = @('WebX 0.3.1', 'WebX Guard includes an unmodified HaGeZi Multi NORMAL list (GPL-3.0).',
        'Source and updates at https://github.com/hagezi/dns-blocklists', 'The bundled list is in Rules/normal.txt.gz in the source package.', '',
        (Get-Content -Raw -LiteralPath 'Brands.md'))
    foreach ($file in Get-ChildItem -LiteralPath Notices -File) { $notices += @('', $file.Name,'', (Get-Content -Raw -LiteralPath $file.FullName)) }
    New-Item -ItemType Directory -Force -Path "$OutDir\Licenses" | Out-Null
    $notices | Set-Content -LiteralPath "$OutDir\Licenses\Components.txt" -Encoding UTF8
    Copy-Item -LiteralPath 'Rules\normal.txt.gz' -Destination "$OutDir\Licenses\normal.txt.gz" -Force
    $options += @(Get-ChildItem -File -Filter *.cs | ForEach-Object FullName)
    & $compiler @options
    if ($LASTEXITCODE) { throw 'WebX build failed.' }
    if ($Test) {
        foreach ($name in 'Address','Guard','CleanLink','WindowsDefaults','ReleasePackage','DownloadSafety','BrowserImport','LoginVault','BookmarkSync','ExtensionPackage','StorePackage','ExtensionStore','ExtensionUpgrade') {
            $sources = @("$name.cs")
            if ($name -eq 'BookmarkSync') { $sources += 'Address.cs','/r:System.Web.Extensions.dll' }
            if ($name -eq 'ExtensionPackage') { $sources += '/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll' }
            if ($name -eq 'StorePackage') { $sources += '/r:System.Security.dll' }
            if ($name -eq 'ExtensionUpgrade') { $sources += '/r:System.Web.Extensions.dll' }
            if ($name -eq 'ExtensionStore') {
                $sources += 'ExtensionPackage.cs','StorePackage.cs','ExtensionUpgrade.cs','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll',
                    '/r:System.Windows.Forms.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Security.dll'
            }
            if ($name -eq 'LoginVault') { $sources += '/r:System.Security.dll' }
            if ($name -eq 'CleanLink') { $sources += 'Address.cs' }
            if ($name -eq 'BrowserImport') { $sources += 'Address.cs','/define:IMPORT_TEST','/r:System.Web.Extensions.dll','/platform:x64' }
            if ($name -eq 'ReleasePackage') {
                $sources += '/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:Microsoft.CSharp.dll'
            }
            & $compiler /nologo /codepage:65001 "/out:$CacheDir\$name.Tests.exe" @sources "Tests\$($name)Tests.cs"
            if ($LASTEXITCODE) { throw "$name test compilation failed." }
            & "$CacheDir\$name.Tests.exe"
            if ($LASTEXITCODE) { throw "$name tests failed." }
        }
    }
    Write-Output "Built $OutDir\WebX.exe"
} finally { Pop-Location }
