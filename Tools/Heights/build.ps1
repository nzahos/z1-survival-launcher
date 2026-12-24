# Maintainer-only offline build. No game content or data tables are embedded.
[CmdletBinding()]
param([string]$Toolchain)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if(!$Toolchain){$Toolchain=Join-Path $root 'Dependencies'}
$Toolchain=(Get-Item -LiteralPath $Toolchain).FullName
$zig=Join-Path $Toolchain 'zig-x86_64-windows-0.14.1\zig.exe'
$codec=Join-Path $Toolchain 'lzham_alpha'
$build=Join-Path $root 'State\Build\heights'
$target=Join-Path $root 'Launcher\height.wasm'
$names='ZIG_GLOBAL_CACHE_DIR','ZIG_LOCAL_CACHE_DIR'
$old=@{}
foreach($key in $names){$old[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
$revision='4f4544d9a490e088ae6fd63692c46d51bec0a392'
if(!(Test-Path -LiteralPath $zig) -or (& $zig version) -ne '0.14.1'){throw 'Expected Zig 0.14.1 (x64) in project dependencies'}
if(!(Test-Path -LiteralPath $codec) -or (& git -C $codec rev-parse HEAD) -ne $revision){throw 'Incorrect LZHAM revision'}
if((& git -C $codec status --porcelain -- include lzhamdecomp)){throw 'The LZHAM checkout is modified'}
[IO.Directory]::CreateDirectory($build)|Out-Null
Push-Location -LiteralPath $build
try{
    $env:ZIG_GLOBAL_CACHE_DIR=Join-Path $build 'zig-cache'
    $env:ZIG_LOCAL_CACHE_DIR=Join-Path $build 'local-cache'
    $source=(Get-ChildItem -LiteralPath "$codec\lzhamdecomp" -Filter '*.cpp' -File|Sort-Object Name).FullName
    if($source.Count -ne 12){throw 'Unexpected decoder sources'}
    # Keep compiler location strings independent of the maintainer's profile and dependency path.
    $arguments=@('c++','-target','wasm32-wasi','-mexec-model=reactor','-std=c++17','-O3','-fno-exceptions',
        '-fno-rtti','-fno-strict-aliasing','-DNDEBUG','-DLZHAM_ANSI_CPLUSPLUS','-Wno-deprecated-declarations',
        '-Wl,--strip-all','-Wl,--export=source','-Wl,--export=ground','-Wl,--max-memory=33554432',
        "-fmacro-prefix-map=$codec=lzham_alpha","-fmacro-prefix-map=$PSScriptRoot=Heights",
        "-I$PSScriptRoot","-I$codec\include","-I$codec\lzhamdecomp",'-include',"$PSScriptRoot\compat.h",
        "$PSScriptRoot\height.cpp")+$source+@('-o','height.wasm')
    & $zig @arguments
    if($LASTEXITCODE){throw 'Unable to build the terrain reader'}
    & "$Toolchain\node-v24.24.0-win-x64\node.exe" -e "const m=new WebAssembly.Module(require('fs').readFileSync('height.wasm')),v=WebAssembly.Module.exports(m);if(!['source','ground','memory'].every(n=>v.some(e=>e.name===n)))throw Error('Missing export');for(let i of WebAssembly.Module.imports(m))if(i.module!=='wasi_snapshot_preview1'||!['proc_exit','fd_write','fd_seek','fd_close','fd_fdstat_get'].includes(i.name))throw Error('Unexpected import '+i.name)"
    if($LASTEXITCODE){throw 'Unexpected WebAssembly interface'}
    $strings=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $build 'height.wasm')))
    if($strings.Contains($codec) -or $strings.Contains($PSScriptRoot) -or $strings -match '(?i)[a-z]:[\\/]Users[\\/]'){
        throw 'A local source path remains in the terrain reader'
    }
    if(!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath 'height.wasm').Hash){
        Copy-Item -LiteralPath 'height.wasm' -Destination $target -Force
    }
    Get-FileHash -LiteralPath $target
}finally{
    Pop-Location
    foreach($key in $names){[Environment]::SetEnvironmentVariable($key,$old[$key],'Process')}
}
