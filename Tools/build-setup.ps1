# Build a small Windows Framework installer with the SDK compiler.
[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$build=Join-Path $root 'State\Build'
$exe=Join-Path $build 'Z1-Setup.exe'
$icon=Join-Path $build 'bootstrap.ico'
$source=Join-Path $root 'Launcher\Delivery'
$sdkVersion=(& dotnet --version)
$sdkRoot=((& dotnet --list-sdks)|Where-Object{ $_.StartsWith($sdkVersion+' [') }| Select-Object -First 1)
if(!$sdkRoot -or $sdkRoot -notmatch '\[(.+)\]$'){throw 'Missing .NET SDK compiler.'}
$compiler=Join-Path $Matches[1] "$sdkVersion\Roslyn\bincore\csc.dll"
$framework=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$refs='mscorlib','System','System.Core','System.Windows.Forms','System.Drawing','System.IO.Compression','System.Net.Http'|ForEach-Object{"/r:$framework\$_.dll"}
if(!(Test-Path -LiteralPath $icon)){& (Join-Path $PSScriptRoot 'launcher-icon.ps1')}
$mark=Join-Path $root 'Launcher\Brand\Mark.jpg'
$files='Bootstrap.cs','Feed.cs','ReleaseKey.cs'|ForEach-Object {Join-Path $source $_}
& dotnet $compiler /nologo /noconfig /nostdlib+ /deterministic+ "/pathmap:$root=/_/source" /warnaserror+ /langversion:5 /codepage:65001 /target:winexe /platform:x64 /optimize+ /debug- "/win32icon:$icon" "/resource:$mark,Mark.jpg" "/out:$exe" $refs $files
if($LASTEXITCODE -ne 0){throw 'Setup compilation failed'}
$bin=Get-Item -LiteralPath $exe
if($bin.VersionInfo.ProductName -ne 'H1Z1 Launcher Setup' -or $bin.VersionInfo.FileVersion -ne '1.5.5.0' -or $bin.Length -gt 200000){throw 'Unexpected setup file'}
"Built $($bin.Name)   $($bin.Length) bytes   $((Get-FileHash -LiteralPath $exe).Hash)"
if($Test){
    & (Join-Path $PSScriptRoot 'check-setup.ps1') -Executable $exe -Check fixture
    & (Join-Path $PSScriptRoot 'check-setup.ps1') -Executable $exe -Check render-test
}
