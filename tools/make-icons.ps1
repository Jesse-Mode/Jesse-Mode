# Makes the round icons in assets\icons from Microsoft Fluent Emoji (MIT license, https://github.com/microsoft/fluentui-emoji).
# Only needed again when an icon is added or changed. Usage: .\make-icons.ps1 <empty folder for the downloads>
param([Parameter(Mandatory)][string]$raw)
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Add-Type -AssemblyName System.Drawing
$out = "$PSScriptRoot\..\assets\icons"; New-Item -ItemType Directory -Force $out, $raw | Out-Null
# name = emoji | top color | bottom color
$list = @'
natural=Studio microphone|#4A4A55|#1B1B20
v_deep=Microphone|#B3261E|#3B0806
v_narrator=Open book|#B9772B|#3C2009
v_female=Woman|#E2508F|#531235
v_male=Man|#3D7BE0|#10264F
v_child=Baby|#F2B544|#6B4008
v_old=Old man|#7F8AA0|#252B38
v_giant=Moai|#8A8F98|#2A2D33
v_chipmunk=Chipmunk|#C9803A|#452307
v_demon=Smiling face with horns|#8D3BD6|#2A0B49
v_monster=Ogre|#D8382C|#4A0A06
v_alien=Alien|#2FB56A|#0A3B20
v_ghost=Ghost|#6C7BD9|#1D2455
v_zombie=Brain|#6E9A3C|#22350C
v_robot=Robot|#3AA0C8|#0D3445
v_cyborg=Mechanical arm|#5C6B8A|#1A2133
v_radio=Radio|#B0763F|#3A220C
v_phone=Telephone|#D0423A|#43100C
v_mega=Megaphone|#F08A2B|#572B05
v_8bit=Alien monster|#7A4BE0|#231050
v_cathedral=Church|#5F86C9|#182B4B
v_cave=Hole|#7C6450|#261B12
v_stadium=Stadium|#37A35C|#0C391C
v_water=Water wave|#2B8FE0|#083055
v_bathroom=Shower|#42B5C4|#0B3F46
v_whisper=Shushing face|#C8943A|#46300A
v_choir=Busts in silhouette|#8066C9|#281B4E
v_drunk=Woozy face|#A8B83A|#3A4009
v_anon=Sunglasses|#50505A|#141417
v_studio=Headphone|#C43A6B|#40101F
v_rage=Fire|#F0542B|#571405
b_boom=Collision|#F07A2B|#572205
b_gameover=Skull|#5A5A66|#17171C
r_serious=Neutral face|#C9A23A|#45340A
r_music=Musical notes|#7A55E0|#22124F
r_clip=Red question mark|#D0423A|#43100C
r_2000years=Hourglass not done|#B9772B|#3C2009
r_ahh=Face screaming in fear|#6C7BD9|#1D2455
r_android=Mobile phone|#3FB06A|#0D3B1F
r_applepay=Credit card|#50505A|#141417
r_impact=Collision|#F07A2B|#572205
r_backintheday=Videocassette|#8066C9|#281B4E
r_barkfart=Dog|#C9803A|#452307
r_bruh=Expressionless face|#7F8AA0|#252B38
r_error=Cross mark|#B3261E|#33100D
r_faaa=Weary face|#E0A12B|#4F3405
r_fail=Thumbs down|#B84A3A|#3A130C
r_fortnite=Man dancing|#9A58D6|#2E1249
r_fbi=Police car light|#3B62D6|#0E1F4C
r_getout=Door|#7C6450|#261B12
r_gulp=Cup with straw|#E2508F|#531235
r_goofy=Zany face|#D6559F|#491232
r_helicopter=Helicopter|#3F9FD6|#0C3650
r_hogrider=Boar|#A8773A|#3A250A
r_indian=Long drum|#F08A2B|#572B05
r_johncena=Trumpet|#4B6FC4|#142347
r_rickroll=Microphone|#C43A6B|#40101F
r_rizz=Smirking face|#E0453A|#4A0D08
r_sadviolin=Violin|#5F86C9|#182B4B
r_sickomode=Fire|#F0542B|#571405
r_spiderman=Spider|#D8382C|#4A0A06
r_spongebob=Sponge|#E6C12B|#4F4205
r_uwu=Pleading face|#E07AA8|#4F1530
r_brb=Television|#5C6B8A|#1A2133
r_wetfart=Dashing away|#8E9A4A|#2D3212
r_dog=Dog face|#C9943A|#46300A
r_whatthehell=Flushed face|#D65A7F|#4A1225
r_running=Person running|#2BB9C9|#063E45
r_bully=Crying face|#3D7BE0|#10264F
default=Musical note|#C2332A|#3B0A07
'@ -split "`r?`n"
$wc = New-Object Net.WebClient
foreach ($l in $list) {
  if (!$l) { continue }
  $k, $r = $l -split '=', 2; $emoji, $c1, $c2 = $r -split '\|'
  $f = "$raw\$k.png"; $s = $emoji.ToLower().Replace(' ', '_'); $b = 'https://raw.githubusercontent.com/microsoft/fluentui-emoji/main/assets/' + [uri]::EscapeDataString($emoji) + '/'
  if (!(Test-Path $f)) { try { $wc.DownloadFile($b + "3D/${s}_3d.png", $f) } catch { try { $wc.DownloadFile($b + "Default/3D/${s}_3d_default.png", $f) } catch { Write-Output "MISSING $k ($emoji)"; continue } } }
  $n = 160; $bmp = New-Object Drawing.Bitmap $n, $n; $g = [Drawing.Graphics]::FromImage($bmp); $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $rect = New-Object Drawing.Rectangle 0, 0, $n, $n
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.ColorTranslator]::FromHtml($c1)), ([Drawing.ColorTranslator]::FromHtml($c2)), 60
  $g.FillRectangle($br, $rect)
  $img = [Drawing.Image]::FromFile($f); $d = 94; $o = [int](($n - $d) / 2); $g.DrawImage($img, $o, $o, $d, $d)
  $bmp.Save("$out\$k.png", [Drawing.Imaging.ImageFormat]::Png); $img.Dispose(); $g.Dispose(); $bmp.Dispose()
}
"icons: " + (Get-ChildItem $out -Filter *.png).Count
