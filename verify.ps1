param([string]$ExecutableName = 'HeadsetHotkey.exe')
$ErrorActionPreference = 'Stop'
if ($ExecutableName -notmatch '^[A-Za-z0-9._-]+\.exe$') { throw 'ExecutableName must be a local exe filename' }
$executablePath = Join-Path $PSScriptRoot $ExecutableName
$testProcess = Start-Process -FilePath $executablePath -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if ($testProcess.ExitCode -ne 0) { throw "Simulated checks failed: $($testProcess.ExitCode)" }
$simulatedResult = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'self-test-result.txt') -Raw
if (-not $simulatedResult.StartsWith('PASS:')) { throw 'Missing successful simulated check result' }
$assembly = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($executablePath))
$snapshot = $assembly.GetType('AudioDiagnostics').GetMethod('Snapshot').Invoke($null, @())
if (@($snapshot.Keys | Where-Object { $_ -like 'error*' }).Count -gt 0) { throw ('Native endpoint check failed: ' + ($snapshot.Values -join '; ')) }
$result = @($simulatedResult.Trim(), 'PASS: native Windows audio enumeration and endpoint settings read.', 'Physical headset button and speech-recognition integration remain unverified.')
$result | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'verification-result.txt') -Encoding UTF8
$result
$snapshot.Values
