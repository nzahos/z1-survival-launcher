# The allowlist contains only command handlers that never call Application.Run,
# display a MessageBox, launch the game, create shortcuts or activate Steam.
[CmdletBinding()]
param(
 [Parameter(Mandatory)][string]$Executable,
 [Parameter(Mandatory)][ValidateSet('component-test','render-test','test-install','test-server','test-catalog','package-test','verify','guide','verify-latest','update-test','rehearse-update')][string]$Check,
 [int]$TimeoutSeconds=1200,
 [switch]$ReturnExitedId
)
$ErrorActionPreference='Stop'
$entry=Get-Item -LiteralPath $Executable
if($entry.VersionInfo.ProductName -ne 'H1Z1 Launcher' -or $entry.VersionInfo.FileVersion -ne '1.5.7.0'){throw 'Unexpected launcher build'}
$spec=[Diagnostics.ProcessStartInfo]::new()
$spec.FileName=$entry.FullName
$spec.WorkingDirectory=$entry.DirectoryName
$spec.UseShellExecute=$false
$spec.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
$spec.CreateNoWindow=$true
$spec.ArgumentList.Add("--$Check")
$spec.RedirectStandardOutput=$true
$spec.RedirectStandardError=$true
$spec.StandardOutputEncoding=[Text.Encoding]::UTF8
$spec.StandardErrorEncoding=[Text.Encoding]::UTF8
$task=[Diagnostics.Process]::Start($spec)
try{
    $out=$task.StandardOutput.ReadToEndAsync()
    $err=$task.StandardError.ReadToEndAsync()
    try{$task.PriorityClass=[Diagnostics.ProcessPriorityClass]::BelowNormal}catch{}
    if(!$task.WaitForExit(1000*$TimeoutSeconds)){throw "Still waiting on test PID $($task.Id)"}
    $output=$out.GetAwaiter().GetResult()
    $errors=$err.GetAwaiter().GetResult()
    if($task.ExitCode -ne 0){throw "Test $Check exited $($task.ExitCode). $errors"}
    if($Check -in 'guide','verify-latest') {return $output}
    if($ReturnExitedId){return $task.Id}
    "Passed $Check"
}finally{$task.Dispose()}
