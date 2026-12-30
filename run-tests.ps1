# Runs the three test projects at the same time, with a hard timeout that kills each whole process tree.
# Usage: pwsh run-tests.ps1 [-TimeoutSeconds 180] [-Configuration Debug] [-Filter <xunit filter>]
# Build Coaxis.sln first. Exits with 0 when all pass, 1 when a test fails and 124 on a timeout.
param(
    [int]$TimeoutSeconds = 180,
    [string]$Configuration = 'Debug',
    [string]$Filter = ''
)

# The tests get a temp folder of their own, because other programs may clean the shared one while they run.
$temp = Join-Path $PSScriptRoot "obj\test-temp\$PID"
$null = New-Item -ItemType Directory -Force $temp
$savedTemp = $env:TEMP
$savedTmp = $env:TMP
$env:TEMP = $env:TMP = $temp

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$runs = foreach ($name in 'Core', 'Cameras', 'ViewModels') {
    $arguments = @('test', "`"$PSScriptRoot\Coaxis.$name.Tests`"", '-c', $Configuration, '--no-build', '--nologo')
    if ($Filter) { $arguments += @('--filter', "`"$Filter`"") }
    $process = Start-Process -FilePath 'dotnet' -ArgumentList $arguments -NoNewWindow -PassThru
    # Touching the handle keeps ExitCode available.
    $null = $process.Handle
    @{ Name = $name; Process = $process }
}

$exitCode = 0
foreach ($run in $runs) {
    $left = [Math]::Max(0, [int]($deadline - (Get-Date)).TotalMilliseconds)
    if (-not $run.Process.WaitForExit($left)) {
        Write-Host "TIMEOUT: $($run.Name) exceeded $TimeoutSeconds s, killing process tree $($run.Process.Id)"
        taskkill /PID $run.Process.Id /T /F | Out-Null
        $exitCode = 124
    } elseif ($run.Process.ExitCode -ne 0) {
        Write-Host "FAILED: $($run.Name) (exit $($run.Process.ExitCode))"
        if ($exitCode -eq 0) { $exitCode = 1 }
    }
}
$env:TEMP = $savedTemp
$env:TMP = $savedTmp
Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
exit $exitCode
