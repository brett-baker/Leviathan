<#
.SYNOPSIS
  Builds the Microsoft Store package (.msix) of Leviathan from the published app.

.DESCRIPTION
  Publishes the app (tools/Publish-App.ps1), lays it out with an AppxManifest and the logos, and packs it with makeappx.
  The Store signs the package itself, so the file for Partner Center is unsigned. To try the package on this PC first, add -TestSign:
  that makes a self-signed certificate whose subject is the Publisher, signs the package with it, and prints how to trust it.

  The three identity values come from Partner Center (Apps and games > the app > Product management > Product identity):
  Package/Identity/Name, Package/Identity/Publisher and Package/Properties/PublisherDisplayName.

.EXAMPLE
  .\tools\New-StorePackage.ps1 -IdentityName 12345Brett.Leviathan -Publisher 'CN=AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE' -PublisherDisplayName 'Brett Baker' -Version 0.2.8.0
#>
param(
  [string]$IdentityName = 'Leviathan.Dev',
  [string]$Publisher = 'CN=Leviathan Dev',
  [string]$PublisherDisplayName = 'Leviathan',
  # Four parts; the Store needs the last to be 0 and every submission higher than the one before.
  [string]$Version = '0.2.8.0',
  [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\store'),
  [switch]$TestSign
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
New-Item -ItemType Directory -Force $Output | Out-Null
$layout = Join-Path $Output 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }

& (Join-Path $PSScriptRoot 'Publish-App.ps1') -Output $layout -Version ($Version -replace '\.0$', '')

# The logos the manifest names, from the app icon.
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $layout 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$source = [System.Drawing.Image]::FromFile((Resolve-Path (Join-Path $root 'tools\icons\Leviathan-256.png')))
foreach ($logo in @(@('StoreLogo', 50), @('Square44x44Logo', 44), @('Square150x150Logo', 150))) {
  $size = $logo[1]
  $bitmap = New-Object System.Drawing.Bitmap $size, $size
  $g = [System.Drawing.Graphics]::FromImage($bitmap)
  $g.InterpolationMode = 'HighQualityBicubic'
  $g.DrawImage($source, 0, 0, $size, $size)
  $g.Dispose()
  $bitmap.Save((Join-Path $assets "$($logo[0]).png"), [System.Drawing.Imaging.ImageFormat]::Png)
  $bitmap.Dispose()
}
$source.Dispose()

$manifest = Get-Content (Join-Path $root 'packaging\AppxManifest.template.xml') -Raw
$manifest = $manifest.Replace('{{IdentityName}}', $IdentityName).Replace('{{Publisher}}', $Publisher).Replace('{{Version}}', $Version).
  Replace('{{DisplayName}}', 'Leviathan').Replace('{{PublisherDisplayName}}', $PublisherDisplayName)
Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding UTF8

$kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$makeappx = Get-ChildItem $kits -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue | Where-Object { $_.FullName -like '*\x64\*' } |
  Sort-Object FullName -Descending | Select-Object -First 1
if (-not $makeappx) { throw 'makeappx.exe was not found: install the Windows SDK (10.0.26100).' }

$package = Join-Path $Output "Leviathan_$Version`_x64.msix"
& $makeappx.FullName pack /d $layout /p $package /o
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }

if ($TestSign) {
  $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName 'Leviathan test' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
  $signtool = Join-Path $makeappx.DirectoryName 'signtool.exe'
  & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $package
  if ($LASTEXITCODE -ne 0) { throw 'signtool failed' }
  $cer = Join-Path $Output 'Leviathan-test.cer'
  Export-Certificate -Cert $cert -FilePath $cer | Out-Null
  Write-Host "Test-signed. To install it here: as administrator run 'Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople', then open the .msix."
}

Write-Host "Package: $package"
