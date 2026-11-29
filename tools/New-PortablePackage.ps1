[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishFolder,
    [Parameter(Mandatory)][string]$OutputFolder,
    [Parameter(Mandatory)][string]$NuGetPackages,
    [Parameter(Mandatory)][string]$LicenseDirectory,
    [string]$RuntimeVersion = '10.0.15'
)

$ErrorActionPreference='Stop'
$publish=(Resolve-Path -LiteralPath $PublishFolder).ProviderPath
$repo=Split-Path -Parent $PSScriptRoot
$exe=Get-Item -LiteralPath (Join-Path $publish 'StructureMap.exe')
$version=$exe.VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid app version: $version" }
if ((Split-Path -Leaf $publish) -cne "StructureMap-$version-win-x64") { throw 'Publish directory must use the release filename without .zip.' }
$cfg=Get-Content -LiteralPath (Join-Path $publish 'StructureMap.runtimeconfig.json') -Raw | ConvertFrom-Json
if (-not $cfg.runtimeOptions.includedFrameworks -or $cfg.runtimeOptions.framework) { throw 'Publish a self-contained Windows x64 build first.' }
foreach ($required in @('coreclr.dll','hostpolicy.dll','PresentationFramework.dll','Vortice.Direct2D1.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $publish $required) -PathType Leaf)) { throw "Missing $required" }
}
foreach ($unsafe in @('项目库','导出','StructureMap.language')) {
    if(Test-Path -LiteralPath (Join-Path $publish $unsafe)) { throw 'Do not package personal project data or settings. Publish into an unused directory.' }
}

$notices=(New-Item -ItemType Directory -Force -Path (Join-Path $publish 'licenses')).FullName
$docs=(New-Item -ItemType Directory -Force -Path (Join-Path $publish 'docs')).FullName
$runtime=Join-Path $NuGetPackages "microsoft.netcore.app.runtime.win-x64\$RuntimeVersion"
$desktop=Join-Path $NuGetPackages "microsoft.windowsdesktop.app.runtime.win-x64\$RuntimeVersion"
Copy-Item -LiteralPath (Join-Path $runtime 'LICENSE.TXT') -Destination (Join-Path $notices 'Microsoft.NET-Runtime-LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $notices 'Microsoft.NET-Runtime-NOTICES.txt')
Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') -Destination (Join-Path $notices 'Microsoft.WindowsDesktop-LICENSE.txt')
foreach ($name in @('Vortice.Windows-LICENSE.txt','Vortice.Mathematics-LICENSE.txt','SharpGenTools-LICENSE.txt')) {
    Copy-Item -LiteralPath (Join-Path $LicenseDirectory $name) -Destination (Join-Path $notices $name)
}
foreach ($name in @('GettingStarted.en.md','はじめに.md','快速入门.md','ReleaseNotes.en.md','ReleaseNotes.ja.md')) {
    Copy-Item -LiteralPath (Join-Path $repo "docs\$name") -Destination (Join-Path $docs $name)
}
Copy-Item -LiteralPath (Join-Path $repo 'CHANGELOG.md') -Destination (Join-Path $docs 'ReleaseNotes.zh-CN.md')
foreach($name in @('START-HERE.txt','THIRD-PARTY.txt')) {
    Copy-Item -LiteralPath (Join-Path $repo "docs\$name") -Destination (Join-Path $publish $name)
}

$out=(New-Item -ItemType Directory -Force -Path $OutputFolder).FullName
$zip=Join-Path $out "StructureMap-$version-win-x64.zip"
if (Test-Path -LiteralPath $zip) { throw "Refusing to replace existing archive: $zip" }
Compress-Archive -LiteralPath $publish -DestinationPath $zip -CompressionLevel Optimal
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256","$hash  $(Split-Path -Leaf $zip)`r`n")
Get-Item -LiteralPath $zip,"$zip.sha256" | Select-Object FullName,Length
