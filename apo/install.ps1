param([string]$Dll, [string]$Mic, [switch]$Remove, [string]$Log)
# Puts the JesseMode voice effect on one microphone, or takes it off again (-Remove). Needs administrator rights.
# The mic's previous effect settings are saved next to this script before anything changes, and -Remove puts them back.
$ErrorActionPreference = 'Stop'
if ($Log) { Start-Transcript -Path $Log -Force | Out-Null }
try {
$clsid = '{E39461F3-5344-45A7-8CE9-81E953D9DB7A}'
$dir = Join-Path $env:ProgramFiles 'Jesse Mode Voice'; $target = Join-Path $dir 'JesseModeVoice.dll'
$fxKey = "SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\$Mic\FxProperties"
$stream = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13' # the composite stream effects: a list, ours runs last
$backup = Join-Path $PSScriptRoot ("backup-" + $Mic.Trim('{}') + ".txt")
$modes = '{d3993a3f-99c2-4402-b5ec-a92a0367664b},5' # the modes the stream effects run in
$backupModes = Join-Path $PSScriptRoot ("backup-modes-" + $Mic.Trim('{}') + ".txt")
$hklm = [Microsoft.Win32.Registry]::LocalMachine

if (-not $Remove) {
  # 1) the DLL where the audio service may read it
  New-Item -ItemType Directory -Force $dir | Out-Null
  Stop-Service audiosrv -Force; Copy-Item $Dll $target -Force; Start-Service audiosrv
  # 2) COM and audio-engine registration
  $k = $hklm.CreateSubKey("SOFTWARE\Classes\CLSID\$clsid"); $k.SetValue('', 'Jesse Mode Voice'); $k.Close()
  $k = $hklm.CreateSubKey("SOFTWARE\Classes\CLSID\$clsid\InprocServer32"); $k.SetValue('', $target); $k.SetValue('ThreadingModel', 'Both'); $k.Close()
  $k = $hklm.CreateSubKey("SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\$clsid")
  $k.SetValue('FriendlyName', 'Jesse Mode Voice'); $k.SetValue('Copyright', 'Jesse Mode')
  foreach ($p in @{ MajorVersion = 1; MinorVersion = 0; Flags = 6; MinInputConnections = 1; MaxInputConnections = 1; MinOutputConnections = 1; MaxOutputConnections = 1; MaxInstances = -1; NumAPOInterfaces = 1 }.GetEnumerator()) { $k.SetValue($p.Key, [int]$p.Value, 'DWord') }
  $k.SetValue('APOInterface0', '{FD7F2B29-24D0-4B5C-B177-592C39F9CA10}'); $k.Close()
  # 3) the mic: remember what it had, then add ours at the end of its stream effects
  $fx = $hklm.OpenSubKey($fxKey, [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree, [Security.AccessControl.RegistryRights]::SetValue -bor [Security.AccessControl.RegistryRights]::ReadKey); if (-not $fx) { $fx = $hklm.CreateSubKey($fxKey) }
  $old = $fx.GetValue($stream)
  if (-not (Test-Path $backup)) { Set-Content -Path $backup -Encoding UTF8 -Value ($(if ($null -eq $old) { '<none>' } else { ($old -join "`n") })) }
  $list = @(); if ($old) { $list = @($old | Where-Object { $_ -ne $clsid }) }
  $fx.SetValue($stream, [string[]]($list + $clsid), 'MultiString')
  # the stream effect runs only in the modes listed here: normal, calls and speech, never raw (JesseMode reads raw)
  $oldModes = $fx.GetValue($modes)
  if (-not (Test-Path $backupModes)) { Set-Content -Path $backupModes -Encoding UTF8 -Value ($(if ($null -eq $oldModes) { '<none>' } else { ($oldModes -join "`n") })) }
  $fx.SetValue($modes, [string[]]@('{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}', '{98951333-B9CD-48B1-A0A3-FF40682D73F7}', '{FC1CFC9B-B9D6-4CFA-B5E0-4BB2166878B2}'), 'MultiString'); $fx.Close()
  # a folder the audio service may write its short log to
  $logDir = Join-Path $env:ProgramData 'Jesse Mode Voice'; New-Item -ItemType Directory -Force $logDir | Out-Null
  icacls $logDir /grant '*S-1-5-19:(OI)(CI)M' /grant '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
  Restart-Service audiosrv -Force
  "installed on $Mic"
} else {
  $fx = $hklm.OpenSubKey($fxKey, [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree, [Security.AccessControl.RegistryRights]::SetValue -bor [Security.AccessControl.RegistryRights]::ReadKey)
  if ($fx) {
    $saved = if (Test-Path $backup) { Get-Content $backup -Encoding UTF8 } else { $null }
    if ($null -eq $saved -or $saved -eq '<none>') { $cur = @($fx.GetValue($stream) | Where-Object { $_ -and $_ -ne $clsid }); if ($cur.Count) { $fx.SetValue($stream, [string[]]$cur, 'MultiString') } else { $fx.DeleteValue($stream, $false) } }
    else { $fx.SetValue($stream, [string[]]@($saved), 'MultiString') }
    $savedModes = if (Test-Path $backupModes) { Get-Content $backupModes -Encoding UTF8 } else { $null }
    if ($null -eq $savedModes -or $savedModes -eq '<none>') { $fx.DeleteValue($modes, $false) } else { $fx.SetValue($modes, [string[]]@($savedModes), 'MultiString') }
    $fx.Close()
  }
  Stop-Service audiosrv -Force
  $hklm.DeleteSubKeyTree("SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\$clsid", $false)
  $hklm.DeleteSubKeyTree("SOFTWARE\Classes\CLSID\$clsid", $false)
  if (Test-Path $target) { Remove-Item $target -Force }
  Start-Service audiosrv
  if (Test-Path $backup) { Remove-Item $backup }
  if (Test-Path $backupModes) { Remove-Item $backupModes }
  "removed from $Mic"
}
} catch { "FAILED: " + $_.Exception.Message; exit 1 }
finally { if ($Log) { Stop-Transcript | Out-Null } }
