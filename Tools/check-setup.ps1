# Test entry points only. No UI, installer handoff or Steam activation.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Executable,[Parameter(Mandatory)][ValidateSet('fixture','render-test','verify-latest')][string]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$test=Join-Path $root 'State\Publisher\Tests'
$build=Join-Path $root 'State\Build'
$bin=Get-Item -LiteralPath $Executable
if($bin.VersionInfo.ProductName -ne 'H1Z1 Launcher Setup' -or $bin.VersionInfo.FileVersion -ne '1.5.4.0'){throw 'Unexpected setup binary'}
$spec=[Diagnostics.ProcessStartInfo]::new()
$spec.FileName=$bin.FullName
$spec.WorkingDirectory=$bin.DirectoryName
$spec.UseShellExecute=$false
$spec.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
$spec.CreateNoWindow=$true
$spec.ArgumentList.Add("--$Check")
if($Check -eq 'fixture'){
    $release=Get-Content -LiteralPath (Join-Path $build 'release.json') -Raw|ConvertFrom-Json
    $spec.ArgumentList.Add((Join-Path $test 'Z1-Release.txt'))
    $spec.ArgumentList.Add($release.path)
}
if($Check -eq 'render-test'){$spec.ArgumentList.Add((Join-Path $build 'bootstrap.png'))}
else{$spec.ArgumentList.Add($test)}
$spec.RedirectStandardOutput=$true
$spec.RedirectStandardError=$true
$p=[Diagnostics.Process]::Start($spec)
try{
    $out=$p.StandardOutput.ReadToEndAsync()
    $err=$p.StandardError.ReadToEndAsync()
    try{$p.PriorityClass=[Diagnostics.ProcessPriorityClass]::BelowNormal}catch{}
    if(!$p.WaitForExit(700000)){throw "Still waiting on test PID $($p.Id)"}
    $output=$out.GetAwaiter().GetResult()
    $errors=$err.GetAwaiter().GetResult()
    if($p.ExitCode -ne 0){throw "Setup test $Check failed. $errors"}
    "Passed setup $Check   $output"
}finally{$p.Dispose()}
