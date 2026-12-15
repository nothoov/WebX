param(
    [string]$AppDir = "$PSScriptRoot\..\dist",
    [string]$OutFile = "$PSScriptRoot\..\WebX-v0.3.1-Setup-x64.exe",
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$source = (Get-Item -LiteralPath "$PSScriptRoot\..").FullName
$browser = (Get-Item -LiteralPath "$AppDir\WebX.exe").FullName
$setup = [IO.Path]::GetFullPath($OutFile)
if ((Get-Item -LiteralPath $browser).VersionInfo.ProductVersion -ne '0.3.1' -or
    (Get-Item -LiteralPath $browser).VersionInfo.ProductName -ne 'WebX' -or
    (Get-Content -LiteralPath "$AppDir\Licenses\Components.txt" -TotalCount 1) -ne 'WebX 0.3.1' -or
    (Get-FileHash -LiteralPath "$AppDir\Licenses\normal.txt.gz").Hash -ne (Get-FileHash -LiteralPath "$source\Rules\normal.txt.gz").Hash) {
    throw 'Build WebX 0.3.1 before creating its installer.'
}
if ($setup -eq $browser -or [IO.Path]::GetExtension($setup) -ne '.exe') { throw 'Use a separate setup executable.' }
$compiler = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('WebX-Setup-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    $flags = @('/nologo','/platform:x64','/target:winexe','/optimize+','/codepage:65001',
        '/r:Microsoft.CSharp.dll',"/win32icon:$source\Art\WebX.ico","/win32manifest:$source\WebX.manifest",
        "/resource:$source\Art\WebX.ico,icon")
    & $compiler @flags /define:REMOVE "/out:$scratch\Uninstall.exe" "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE) { throw 'Failed to compile the uninstaller.' }
    $files = @("$AppDir\Licenses\Components.txt","$AppDir\Licenses\normal.txt.gz",$browser,"$scratch\Uninstall.exe")
    $checks = for($i=0; $i -lt $files.Count; $i++) {
        $path = (Get-Item -LiteralPath $files[$i]).FullName
        $flags += "/resource:$path,file$i"
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    }
    Set-Content -LiteralPath "$scratch\hashes.txt" -Value $checks -Encoding ASCII
    & $compiler @flags "/resource:$scratch\hashes.txt,hashes" "/out:$setup" "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE) { throw 'Failed to compile the installer.' }
    if ($Test) {
        $process = Start-Process -WindowStyle Hidden -FilePath $setup -ArgumentList '--test-payload' -Wait -PassThru
        if ($process.ExitCode -ne 0) { throw "Installer payload check failed with code $($process.ExitCode)." }
        'PASS setup payload hashes, test extraction and rollback without Windows registration'
    }
    "Built $setup"
} finally {
    foreach ($file in 'hashes.txt','Uninstall.exe') {
        $path = Join-Path $scratch $file
        if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}
    }
    [IO.Directory]::Delete($scratch,$false)
}
