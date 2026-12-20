# Builds the JesseMode voice effect (JesseModeVoice.dll) with the free Visual Studio Build Tools.
$here = $PSScriptRoot; $out = Join-Path $here 'bin'; New-Item -ItemType Directory -Force $out | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -products * -latest -property installationPath
if (-not $vs) { throw 'Visual Studio Build Tools not found' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
# static C runtime: the audio service needs nothing else installed
$cmd = "`"$vcvars`" >nul 2>nul && cd /d `"$here`" && cl /nologo /O2 /W3 /EHsc /MT /LD /DUNICODE /D_UNICODE JesseApo.cpp /Fo`"$out\\`" /link /DEF:JesseApo.def /IMPLIB:`"$out\JesseApo.lib`" /OUT:`"$out\JesseModeVoice.dll`" ole32.lib advapi32.lib user32.lib"
cmd /c $cmd
if ($LASTEXITCODE) { throw 'build failed' }
Get-Item "$out\JesseModeVoice.dll" | Select-Object Name, Length
