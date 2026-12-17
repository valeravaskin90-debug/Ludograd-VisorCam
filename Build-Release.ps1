param(
 [string]$GameDir,
 [string]$BepInExCore,
 [switch]$NoPackage
)
$ErrorActionPreference = 'Stop'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the .NET 8 SDK first.' }
if (-not $GameDir) {
 $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
 $roots = @(if ($steam) {
  $steam
  $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
  if (Test-Path -LiteralPath $vdf) {
   foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]+)"')) { $m.Groups[1].Value.Replace('\\','\') }
  }
 })
 $GameDir = $roots | ForEach-Object {Join-Path $_ 'steamapps\common\Lethal Company'} |
  Where-Object {Test-Path -LiteralPath (Join-Path $_ 'Lethal Company_Data\Managed\Assembly-CSharp.dll')} |
  Select-Object -First 1
}
if (-not $GameDir) { throw 'Pass -GameDir with the folder containing Lethal Company.exe.' }
$managed = Join-Path $GameDir 'Lethal Company_Data\Managed'
if (-not (Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll'))) { throw "Game assemblies not found: $managed" }
if (-not $BepInExCore) {
 $profiles = Join-Path $env:APPDATA 'r2modmanPlus-local\LethalCompany\profiles'
 $BepInExCore = @(if(Test-Path -LiteralPath $profiles){
  Get-ChildItem -LiteralPath $profiles -Directory | ForEach-Object {Join-Path $_.FullName 'BepInEx\core'}
 }
 (Join-Path $GameDir 'BepInEx\core')) | Where-Object {Test-Path -LiteralPath (Join-Path $_ 'BepInEx.dll')} | Select-Object -First 1
}
if (-not $BepInExCore -or -not (Test-Path -LiteralPath (Join-Path $BepInExCore 'BepInEx.dll'))) { throw 'Pass -BepInExCore pointing to the BepInEx\core folder in your mod profile.' }
$managed=(Resolve-Path -LiteralPath $managed).Path
$BepInExCore=(Resolve-Path -LiteralPath $BepInExCore).Path
Push-Location $PSScriptRoot
try {
 & dotnet run --project tests/WireTests.csproj -c Release -- tests/fixture.jpg
 if ($LASTEXITCODE -ne 0) {throw 'Tests failed; no package built.'}
 & dotnet build Ludograd.VisorCam.csproj -c Release "-p:GameManaged=$managed" "-p:BepInExCore=$BepInExCore"
 if ($LASTEXITCODE -ne 0) {throw 'Build failed; no package built.'}
 $dll = Join-Path $PSScriptRoot 'bin\Release\netstandard2.1\Ludograd.VisorCam.dll'
 if (-not $NoPackage) {
  Add-Type -AssemblyName System.IO.Compression
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $output = Join-Path $PSScriptRoot 'dist'
  New-Item -ItemType Directory -Force -Path $output | Out-Null
  $manifest=Get-Content -LiteralPath 'packaging\manifest.json' -Raw | ConvertFrom-Json
  $zip=Join-Path $output ("Ludograd-VisorCam-"+$manifest.version_number+".zip")
  $tmp=Join-Path $output ([IO.Path]::GetRandomFileName())
  $archive=[IO.Compression.ZipFile]::Open($tmp,[IO.Compression.ZipArchiveMode]::Create)
  try {
   foreach($file in 'manifest.json','README.md','CHANGELOG.md','icon.png'){
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path (Join-Path $PSScriptRoot 'packaging') $file),$file) | Out-Null
   }
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,'plugins/VisorCam/Ludograd.VisorCam.dll') | Out-Null
  } finally {$archive.Dispose()}
  Move-Item -LiteralPath $tmp -Destination $zip -Force
  Write-Host "Package: $zip"
 }
 Write-Host "DLL: $dll"
} finally { Pop-Location }
