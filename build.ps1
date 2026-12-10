param([string]$OutputName = 'HeadsetHotkey.exe')
$ErrorActionPreference = 'Stop'
if ($OutputName -notmatch '^[A-Za-z0-9._-]+\.exe$') { throw 'OutputName must be a local exe filename' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$outputFile = Join-Path $PSScriptRoot $OutputName
$sourceFile = Join-Path $PSScriptRoot 'HeadsetHotkey.cs'
$diagnosticsFile = Join-Path $PSScriptRoot 'Diagnostics.cs'
$sessionFile = Join-Path $PSScriptRoot 'DiagnosticsSession.cs'
$assemblyInfoFile = Join-Path $PSScriptRoot 'AssemblyInfo.cs'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$outputFile" $sourceFile $diagnosticsFile $sessionFile $assemblyInfoFile
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
