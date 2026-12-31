<#
.SYNOPSIS
  Packs a published Menew (artifacts/publish/<rid>) as the Microsoft Store package, Menew-<rid>-Store.msix.
  The Store signs it: the file is for submission in Partner Center and does not install by itself.
#>
param(
  [Parameter(Mandatory)] [ValidateSet('win-x64', 'win-arm64')] [string] $Rid,
  [string] $OutputDir = 'artifacts/releases'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location (Split-Path -Parent $PSScriptRoot)

function Find-SdkTool([string] $name) {
  $tool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\$name" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
  if (-not $tool) { throw "$name not found: install the Windows SDK" }
  $tool.FullName
}

# Store versions are a.b.c.0 with a > 0: 0.1.0-beta.1 is 1.1.1.0, the stable 0.1.0 is 1.1.99.0
$version = ([xml](Get-Content Directory.Build.props)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if ($version -notmatch '^(\d+)\.(\d+)\.(\d+)(-beta\.(\d+))?$') { throw "cannot map version $version to an MSIX version" }
$build = [int]$Matches[3] * 100 + $(if ($Matches.ContainsKey(5)) { [int]$Matches[5] } else { 99 })
$msixVersion = '{0}.{1}.{2}.0' -f ([int]$Matches[1] + 1), $Matches[2], $build

$identity = Get-Content packaging/msix/identity.json -Raw | ConvertFrom-Json
$stage = "artifacts/msix/$Rid"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage, $OutputDir | Out-Null
Copy-Item -Recurse -Force "artifacts/publish/$Rid/*" $stage
Get-ChildItem $stage -Recurse -Filter *.pdb | Remove-Item -Force
Copy-Item -Force packaging/msix/Assets/* (New-Item -ItemType Directory -Force "$stage/Assets")
# a packaged app's XAML resources are looked up in resources.pri
Copy-Item -Force "$stage/Menew.pri" "$stage/resources.pri"

$manifest = Get-Content packaging/msix/AppxManifest.xml -Raw
$values = @{
  '{{NAME}}' = $identity.name; '{{PUBLISHER}}' = $identity.publisher; '{{PUBLISHER_DISPLAY}}' = $identity.publisherDisplayName
  '{{VERSION}}' = $msixVersion; '{{ARCH}}' = @{ 'win-x64' = 'x64'; 'win-arm64' = 'arm64' }[$Rid]
}
foreach ($key in $values.Keys) { $manifest = $manifest.Replace($key, [Security.SecurityElement]::Escape($values[$key])) }
Set-Content "$stage/AppxManifest.xml" $manifest -Encoding utf8NoBOM

$msix = "$OutputDir/Menew-$Rid-Store.msix"
& (Find-SdkTool makeappx.exe) pack /o /d $stage /p $msix
if ($LASTEXITCODE -ne 0) { throw "makeappx exited with code $LASTEXITCODE" }

# Attach it to releases only once the name is reserved in the Store (a placeholder identity cannot be submitted).
# release.yml uploads what assets.<rid>.json lists.
$list = "$OutputDir/assets.$Rid.json"
if ($identity.reserved -and (Test-Path $list)) {
  $assets = @(Get-Content $list -Raw | ConvertFrom-Json) + [pscustomobject]@{ RelativeFileName = "Menew-$Rid-Store.msix"; Type = 'Msix' }
  ConvertTo-Json -InputObject $assets | Set-Content $list
}

# In CI, install and start the package on the runner: a test certificate signs a copy
if ($env:GITHUB_ACTIONS -and $Rid -eq 'win-x64') {
  $cert = New-SelfSignedCertificate -Type Custom -Subject $identity.publisher -KeyUsage DigitalSignature `
    -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
  $cer = "$env:RUNNER_TEMP/msix-test.cer"
  Export-Certificate -Cert $cert -FilePath $cer | Out-Null
  Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
  $signed = "$env:RUNNER_TEMP/msix-test.msix"
  Copy-Item -Force $msix $signed
  & (Find-SdkTool signtool.exe) sign /fd SHA256 /sha1 $cert.Thumbprint $signed
  if ($LASTEXITCODE -ne 0) { throw "signtool exited with code $LASTEXITCODE" }
  Get-Process Menew -ErrorAction SilentlyContinue | Stop-Process -Force
  Add-AppxPackage -Path $signed
  try {
    $package = Get-AppxPackage -Name $identity.name
    Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!Menew"
    Start-Sleep -Seconds 10
    $running = @(Get-Process Menew -ErrorAction SilentlyContinue)
    if ($running.Count -ne 1 -or $running[0].Path -notlike "$($package.InstallLocation)*") {
      Get-Content "$env:LOCALAPPDATA\Packages\$($package.PackageFamilyName)\LocalCache\Local\Menew\logs\menew.log" -ErrorAction SilentlyContinue
      throw "the packaged Menew is not running after 10 s"
    }
    Write-Host "MSIX $msixVersion installed and started."
  }
  finally {
    Get-Process Menew -ErrorAction SilentlyContinue | Stop-Process -Force
    Get-AppxPackage -Name $identity.name | Remove-AppxPackage
    Remove-Item "Cert:\LocalMachine\TrustedPeople\$($cert.Thumbprint)", "Cert:\CurrentUser\My\$($cert.Thumbprint)" -ErrorAction SilentlyContinue
  }
}
