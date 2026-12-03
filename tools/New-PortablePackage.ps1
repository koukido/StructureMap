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
$cfg=Get-Content -LiteralPath (Join-Path $publish 'StructureMap.runtimeconfig.json') -Raw | ConvertFrom-Json
if (-not $cfg.runtimeOptions.includedFrameworks -or $cfg.runtimeOptions.framework) { throw 'Publish a self-contained Windows x64 build first.' }
foreach ($required in @('coreclr.dll','hostpolicy.dll','PresentationFramework.dll','Vortice.Direct2D1.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $publish $required) -PathType Leaf)) { throw "Missing $required" }
}
foreach ($unsafe in @('项目库','导出','StructureMap.language')) {
    if(Test-Path -LiteralPath (Join-Path $publish $unsafe)) { throw 'Do not package personal project data or settings. Publish into an unused directory.' }
}

$rootName="StructureMap-$version-win-x64"
$files=[ordered]@{}
# Runtime files are not launcher choices. Keep .NET helpers and the editor together under app/.
foreach($file in Get-ChildItem -LiteralPath $publish -File -Recurse) {
    $relative=$file.FullName.Substring($publish.Length+1).Replace('\','/')
    if($file.Extension -eq '.pdb' -or $relative -match '^(?:docs/|licenses/|START-HERE\.txt$|THIRD-PARTY\.txt$|Start StructureMap\.cmd$)') { continue }
    if($relative -match '(^|/)(项目库|导出|StructureMap\.language)(/|$)') { throw "Unexpected project data: $relative" }
    $files["app/$relative"]=$file.FullName
}
function Add-PortableFile([string]$Entry,[string]$Source) {
    $files[$Entry]=(Get-Item -LiteralPath $Source -ErrorAction Stop).FullName
}
$runtime=Join-Path $NuGetPackages "microsoft.netcore.app.runtime.win-x64\$RuntimeVersion"
$desktop=Join-Path $NuGetPackages "microsoft.windowsdesktop.app.runtime.win-x64\$RuntimeVersion"
Add-PortableFile 'licenses/Microsoft.NET-Runtime-LICENSE.txt' (Join-Path $runtime 'LICENSE.TXT')
Add-PortableFile 'licenses/Microsoft.NET-Runtime-NOTICES.txt' (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT')
Add-PortableFile 'licenses/Microsoft.WindowsDesktop-LICENSE.txt' (Join-Path $desktop 'LICENSE')
foreach ($name in @('Vortice.Windows-LICENSE.txt','Vortice.Mathematics-LICENSE.txt','SharpGenTools-LICENSE.txt')) {
    Add-PortableFile "licenses/$name" (Join-Path $LicenseDirectory $name)
}
foreach ($name in @('GettingStarted.en.md','はじめに.md','快速入门.md','ReleaseNotes.en.md','ReleaseNotes.ja.md')) {
    Add-PortableFile "docs/$name" (Join-Path $repo "docs\$name")
}
Add-PortableFile 'docs/ReleaseNotes.zh-CN.md' (Join-Path $repo 'CHANGELOG.md')
foreach($name in @('Start StructureMap.cmd','START-HERE.txt','THIRD-PARTY.txt')) {
    Add-PortableFile $name (Join-Path $repo "docs\$name")
}

$out=(New-Item -ItemType Directory -Force -Path $OutputFolder).FullName
$zip=Join-Path $out "$rootName.zip"
if (Test-Path -LiteralPath $zip) { throw "Refusing to replace existing archive: $zip" }
$pending=Join-Path $out "$rootName.$([Guid]::NewGuid().ToString('N')).partial"
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $archive=[IO.Compression.ZipFile]::Open($pending,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,$entry.Value,"$rootName/$($entry.Key)",[IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $archive.Dispose() }
    [IO.File]::Move($pending,$zip)
}
finally {
    if (Test-Path -LiteralPath $pending -PathType Leaf) { Remove-Item -LiteralPath $pending }
}
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256","$hash  $(Split-Path -Leaf $zip)`r`n")
Get-Item -LiteralPath $zip,"$zip.sha256" | Select-Object FullName,Length
