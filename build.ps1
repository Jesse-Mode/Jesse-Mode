# Builds JesseMode with the C# compiler that ships with Windows. Usage: .\build.ps1
# Needs Node (nodejs.org) for tools\links.js, and the Visual Studio Build Tools the first time, for the voice effect (apo\build.ps1)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $src = "$root\src"; $bin = "$root\build"; $dist = "$root\dist"
New-Item -ItemType Directory -Force $bin, $dist | Out-Null
# the addresses and ids of services.json, as files to build in (and the three websites)
& node "$root\tools\links.js"; if ($LASTEXITCODE) { throw 'services.json needs a look (see above)' }
$links = "$bin\links"
# this program's own keys: made once, then never again (an installed copy accepts only updates signed with the same one)
& node "$root\tools\make-keys.js"; if ($LASTEXITCODE) { throw 'the keys could not be made' }
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'; $csc = "$fx\csc.exe"; $wpf = "$fx\WPF"

# icon and logo from assets\logo.png (its white corners are cut away)
Add-Type -AssemblyName System.Drawing
$frames = @(); $logo = [Drawing.Image]::FromFile("$root\assets\logo.png")
foreach ($s in 256, 64, 48, 32, 24, 16) {
  $b = New-Object Drawing.Bitmap $s, $s; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
  # rounded like the logo, a hair inside it so no white shows at the edge
  $e = $s * 0.004; $d = $s * 0.48; $q = $s - $e - $d
  # scale first, then paint it through the rounded shape so the edge is smooth; small sizes are cropped closer so the J stays readable
  $n = $logo.Width; $crop = 0; if ($s -le 32) { $crop = $n * 0.09 }
  $sc = New-Object Drawing.Bitmap $s, $s; $g2 = [Drawing.Graphics]::FromImage($sc); $g2.InterpolationMode = 'HighQualityBicubic'; $g2.PixelOffsetMode = 'HighQuality'
  $g2.DrawImage($logo, (New-Object Drawing.Rectangle 0, 0, $s, $s), (New-Object Drawing.Rectangle $crop, $crop, ($n - 2 * $crop), ($n - 2 * $crop)), 'Pixel'); $g2.Dispose()
  $path = New-Object Drawing.Drawing2D.GraphicsPath; $path.AddArc($e, $e, $d, $d, 180, 90); $path.AddArc($q, $e, $d, $d, 270, 90); $path.AddArc($q, $q, $d, $d, 0, 90); $path.AddArc($e, $q, $d, $d, 90, 90); $path.CloseFigure()
  $tb = New-Object Drawing.TextureBrush $sc; $g.FillPath($tb, $path); $tb.Dispose()
  $m = New-Object IO.MemoryStream; $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $frames += , @($s, $m.ToArray())
  if ($s -eq 256) { [IO.File]::WriteAllBytes("$bin\logo.png", $m.ToArray()) }
  $g.Dispose(); $b.Dispose(); $sc.Dispose()
}
$logo.Dispose()
$o = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $o
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count); $off = 6 + 16 * $frames.Count
foreach ($f in $frames) { $d = [byte]($f[0] % 256); $w.Write($d); $w.Write($d); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$f[1].Length); $w.Write([uint32]$off); $off += $f[1].Length }
foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
[IO.File]::WriteAllBytes("$bin\JesseMode.ico", $o.ToArray())

$manifest = '<?xml version="1.0" encoding="utf-8"?><assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"><trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges><requestedExecutionLevel level="asInvoker" uiAccess="false"/></requestedPrivileges></security></trustInfo><compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></application></compatibility></assembly>'
[IO.File]::WriteAllText("$bin\app.manifest", $manifest)

$common = '/nologo', '/optimize+', '/unsafe', '/codepage:65001', '/platform:x64', '/warn:3', "/lib:$wpf", '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll', '/r:System.Runtime.Serialization.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Security.dll', '/r:System.Numerics.dll', '/r:System.IO.Compression.dll', '/r:Microsoft.VisualBasic.dll', '/r:System.ServiceProcess.dll'
$core = 'Tour', 'Perf', 'Support', 'Wasapi', 'Dsp', 'Psola', 'MixFx', 'Denoise', 'MicFx', 'Engine', 'Lang', 'Model', 'Sounds', 'Mixer', 'Account', 'Backup', 'Chime', 'Gpu', 'Media', 'VideoReader', 'Vertical', 'Captions', 'VerticalMake', 'VideoEdit', 'Games', 'Capture', 'CrossArt', 'Camera', 'Hear', 'Pro', 'Split' | ForEach-Object { "$src\$_.cs" }
$ui = 'GamesUi', 'TourUi', 'SupportUi', 'Program', 'Stage', 'Policy', 'Login', 'App', 'Look', 'Splash', 'Round', 'Motion', 'VoicesUi', 'SoundsUi', 'KeysUi', 'SettingsUi', 'Dialogs', 'MixerUi', 'MicUi', 'Extras', 'Overlay', 'CaptureUi', 'CapArt', 'CapPages', 'CamUi', 'Hover', 'Later', 'Updates', 'NavArt', 'Vinyl', 'MixUi', 'MixProjects', 'MixToolsBar', 'MixUndo', 'MixConvert', 'MixTimeline', 'ColorPick', 'Trim', 'ClipUi', 'EditUi', 'NowPlaying', 'Community', 'LibraryUi', 'VoiceFx', 'HearUi', 'ProUi', 'Wheel', 'PageHelp', 'Notify' | ForEach-Object { "$src\$_.cs" }
$ui += "$links\Links.cs"
$wm = "$env:windir\System32\WinMetadata"; $winrt = "/r:$wm\Windows.Media.winmd", "/r:$wm\Windows.Foundation.winmd", "/r:$wm\Windows.Services.winmd", "/r:$wm\Windows.Storage.winmd", "/r:$fx\System.Runtime.dll" # the media sessions of Windows (song window)
$res = @(Get-ChildItem "$root\assets\icons\*.png" | ForEach-Object { "/res:$($_.FullName),icons/$($_.Name)" })
$res += @(Get-ChildItem "$root\assets\games\*.png" | ForEach-Object { "/res:$($_.FullName),games/$($_.Name)" }) # the picture of each known game: our own drawings (tools/game-cards.js)
$res += @(Get-ChildItem "$root\assets\reactions\*.mp3" | ForEach-Object { "/res:$($_.FullName),reactions/$($_.Name)" })
$res += "/res:$root\assets\discord-studio.png,discord-studio.png" # the Discord setting the first start shows
$res += @(Get-ChildItem "$root\assets\lang\*.txt" | ForEach-Object { "/res:$($_.FullName),lang/$($_.Name)" }) # the other languages
$res += "/res:$root\assets\noise.spec,noise.spec" # the white noise colour (measured from the user's recording)
$res += "/res:$root\assets\rnn.bin,rnn.bin","/res:$root\assets\licenses\rnnoise.txt,rnnoise.txt"
# your Google sign-in client (a "Desktop app" client, downloaded as JSON). Without it the app says sign-in is not set up
if (Test-Path "$root\keys\google.json") { $res += "/res:$root\keys\google.json,google.json" }
# the public key that checks Pro licences; its private half is only on the server
$res += "/res:$root\keys\pro-public.xml,pro.pub"
# the ids of services.json: the Pro server, Discord, Microsoft and the Firebase project of the library. Each one left empty is simply not built in
foreach ($f in 'pro.json', 'discord.txt', 'microsoft.txt', 'firebase.json') { if (Test-Path "$links\$f") { $res += "/res:$links\$f,$f" } }
# JesseMode's own mic: the audio effect (apo\build.ps1 builds it with the free Visual Studio Build Tools)
$dll = Get-Item "$root\apo\bin\JesseModeVoice.dll" -ErrorAction SilentlyContinue
if (-not $dll -or $dll.LastWriteTime -lt (Get-Item "$root\apo\JesseApo.cpp").LastWriteTime) { & "$root\apo\build.ps1" }
$res += "/res:$root\apo\bin\JesseModeVoice.dll,JesseModeVoice.dll"
& $csc $common /target:winexe "/out:$bin\JesseMode.exe" "/win32icon:$bin\JesseMode.ico" "/win32manifest:$bin\app.manifest" "/res:$src\Theme.xaml,Theme.xaml" "/res:$src\Main.xaml,Main.xaml" "/res:$bin\JesseMode.ico,JesseMode.ico" "/res:$bin\logo.png,logo.png" "/res:$root\assets\range.jpg,range.jpg" "/res:$root\assets\startup.wav,startup.wav" "/res:$root\assets\game-window.png,game-window.png" "/res:$root\keys\update-public.xml,update.pub" $winrt $res $core $ui
if ($LASTEXITCODE) { throw 'app build failed' }
& $csc $common /target:exe "/out:$bin\Tests.exe" "/res:$root\assets\rnn.bin,rnn.bin" "/res:$root\assets\noise.spec,noise.spec" "/res:$root\keys\pro-public.xml,pro.pub" @(Get-ChildItem "$root\assets\lang\*.txt" | ForEach-Object { "/res:$($_.FullName),lang/$($_.Name)" }) @(Get-ChildItem "$root\assets\games\*.png" | ForEach-Object { "/res:$($_.FullName),games/$($_.Name)" }) $core "$src\Tests.cs" "$src\CapTests.cs"
if ($LASTEXITCODE) { throw 'test build failed' }
# the installer shows the version of the program it carries
[IO.File]::WriteAllText("$bin\ver.txt", [regex]::Match([IO.File]::ReadAllText("$src\Program.cs"), 'AssemblyVersion\("([\d.]+)"\)').Groups[1].Value)
& $csc $common /target:winexe "/out:$dist\JesseMode-Setup.exe" "/win32icon:$bin\JesseMode.ico" "/win32manifest:$bin\app.manifest" "/res:$bin\JesseMode.exe,payload" "/res:$bin\ver.txt,ver.txt" "/res:$bin\logo.png,logo.png" "$src\Setup.cs" "$src\Stage.cs" "$src\Update.cs"
if ($LASTEXITCODE) { throw 'setup build failed' }
# Every installer is signed: installed copies only run an update that carries this signature
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider (New-Object Security.Cryptography.CspParameters 24); $rsa.PersistKeyInCsp = $false
$rsa.FromXmlString([IO.File]::ReadAllText("$root\keys\update-private.xml"))
$sig = $rsa.SignData([IO.File]::ReadAllBytes("$dist\JesseMode-Setup.exe"), [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')); $rsa.Dispose()
[IO.File]::WriteAllBytes("$dist\JesseMode-Setup.exe.sig", $sig)
Get-Item "$bin\JesseMode.exe", "$dist\JesseMode-Setup.exe" | Select-Object Name, Length
