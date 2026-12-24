# Rebuild the graphical applications from the public source tree, Windows x64.
# No Steam depot, publisher secrets, host settings or saves are needed.
[CmdletBinding()]
param([string]$Toolchain)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(!$Toolchain){$Toolchain=Join-Path $root 'Dependencies'}
$inputs=(Get-Item -LiteralPath $Toolchain).FullName
$build=Join-Path $root 'State\Build'
$metadata=Join-Path $root 'Metadata'
[void][IO.Directory]::CreateDirectory($build)
$expected=@{
    'depot.tsv'='C0DDECC9670325FFE4F677B09081C90E1F8A2EB0357172467E00330FCC1820C4'
    'upstream.tsv'='4E7EB83025EC56EEA86243F47904B09B2486DC61857F5FA960BB3A0CF7893183'
}
foreach($name in $expected.Keys){
    $file=Join-Path $metadata $name
    if((Get-FileHash -LiteralPath $file).Hash -ne $expected[$name]){throw "Unexpected file list $name"}
    [IO.File]::Copy($file,(Join-Path $build $name),$true)
}
$node=Join-Path $inputs 'node-v24.24.0-win-x64\node.exe'
if((Get-FileHash -LiteralPath $node).Hash -ne '48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E'){throw 'Check Node.js 24.24.0'}
Push-Location -LiteralPath $root
try{
    & .\Tools\launcher-icon.ps1
    & .\Tools\build-setup.ps1
    & .\Tools\Heights\build.ps1 -Toolchain $inputs
    foreach($file in Get-ChildItem Launcher,Tools,Tests -Filter '*.cjs' -File){
        & $node --check $file.FullName
        if($LASTEXITCODE){throw "Review $file"}
    }
    $project='Launcher\Desktop\Desktop.csproj'
    dotnet restore $project -r win-x64 --locked-mode --disable-parallel
    if($LASTEXITCODE){throw 'Check the .NET SDK and NuGet access'}
    dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore --disable-build-servers -m:2 -o 'State\Build\Published' -p:UseSharedCompilation=false
    if($LASTEXITCODE){throw 'Desktop build failed'}
    $exe=Join-Path $build 'Published\H1Z1 Launcher.exe'
    & .\Tools\headless-check.ps1 -Executable $exe -Check package-test
    "Setup application and launcher built under $build"
}finally{Pop-Location}
