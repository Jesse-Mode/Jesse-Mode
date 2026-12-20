# Builds the Microsoft Store package (dist\JesseMode.msix) from build\JesseMode.exe. Run build.ps1 first.
# The Store signs the package itself. The identity comes from services.json > microsoftStore, where you paste the values of
# Partner Center > Apps and games > Jesse Mode > Product identity. Without them a local test package is made.
param([string]$Version = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $id = (Get-Content "$PSScriptRoot\services.json" -Raw -Encoding UTF8 | ConvertFrom-Json).microsoftStore
$Name = if ($id.name) { $id.name } else { 'JesseMode.Test' }; $Publisher = if ($id.publisher) { $id.publisher } else { 'CN=JesseMode Test' }; $PublisherName = if ($id.publisherName) { $id.publisherName } else { 'Jesse Mode' }
$bin = "$root\build"; $dist = "$root\dist"; $lay = "$bin\msix"
# the SDK build tools in tools\sdk, or else an installed Windows SDK (newest first)
$mk = Get-ChildItem "$root\tools\sdk", "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue | Where-Object FullName -match '\\x64\\' | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $mk) { throw 'makeappx.exe is missing: tools\sdk holds the Microsoft.Windows.SDK.BuildTools package' }
# The Store wants four numbers and the last one zero
if (-not $Version) { $v = (Get-Item "$bin\JesseMode.exe").VersionInfo; $Version = "$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart).0" }

if (Test-Path $lay) { Remove-Item $lay -Recurse -Force }
New-Item -ItemType Directory -Force "$lay\Assets" | Out-Null
Copy-Item "$bin\JesseMode.exe" $lay

# Icons: the red J on its own, drawn on a transparent square with some room around it
Add-Type -AssemblyName System.Drawing
$logo = [Drawing.Image]::FromFile("$root\assets\logo.png")
function Save-Icon([string]$file, [int]$w, [int]$h, [double]$fill) {
  $b = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($b)
  $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $s = [int]([Math]::Min($w, $h) * $fill); $g.DrawImage($logo, [int](($w - $s) / 2), [int](($h - $s) / 2), $s, $s)
  $g.Dispose(); $b.Save("$lay\Assets\$file", [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
}
Save-Icon 'StoreLogo.png' 50 50 1
Save-Icon 'Square44x44Logo.png' 44 44 1
Save-Icon 'Square150x150Logo.png' 150 150 0.66
Save-Icon 'Wide310x150Logo.png' 310 150 0.66
foreach ($n in 16, 24, 32, 48, 256) { Save-Icon "Square44x44Logo.targetsize-$n.png" $n $n 1; Save-Icon "Square44x44Logo.targetsize-${n}_altform-unplated.png" $n $n 1 }
$logo.Dispose()

$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
  xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  xmlns:desktop6="http://schemas.microsoft.com/appx/manifest/desktop/windows10/6"
  IgnorableNamespaces="uap uap10 desktop rescap desktop6">
  <Identity Name="$Name" Publisher="$Publisher" Version="$Version" ProcessorArchitecture="x64"/>
  <Properties>
    <DisplayName>Jesse Mode</DisplayName>
    <PublisherDisplayName>$PublisherName</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
    <Description>Voice changer, reactions soundboard and per-app mixer for Windows.</Description>
    <desktop6:RegistryWriteVirtualization>disabled</desktop6:RegistryWriteVirtualization>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0"/>
  </Dependencies>
  <Resources>
    <Resource Language="ar"/>
    <Resource Language="en-us"/>
  </Resources>
  <Applications>
    <Application Id="JesseMode" Executable="JesseMode.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="Jesse Mode" Description="Voice changer, reactions soundboard and per-app mixer"
        BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png"/>
      </uap:VisualElements>
      <Extensions>
        <desktop:Extension Category="windows.startupTask" Executable="JesseMode.exe" EntryPoint="Windows.FullTrustApplication" uap10:Parameters="--tray">
          <desktop:StartupTask TaskId="JesseModeStartup" Enabled="true" DisplayName="Jesse Mode"/>
        </desktop:Extension>
      </Extensions>
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust"/>
    <rescap:Capability Name="allowElevation"/>
    <rescap:Capability Name="unvirtualizedResources"/>
    <DeviceCapability Name="microphone"/>
    <DeviceCapability Name="webcam"/>
  </Capabilities>
</Package>
"@
[IO.File]::WriteAllText("$lay\AppxManifest.xml", $manifest, (New-Object Text.UTF8Encoding $false))

& $mk.FullName pack /d $lay /p "$dist\JesseMode.msix" /o /h SHA256 | Select-Object -Last 2
if ($LASTEXITCODE) { throw 'makeappx failed' }
Get-Item "$dist\JesseMode.msix" | Select-Object Name, Length
"Identity: $Name  $Publisher  $Version"
