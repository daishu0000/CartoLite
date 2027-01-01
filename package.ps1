$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
$packageName = "CartoLite-v$version-win-x64"
$staging = "artifacts/$packageName"
$out = "$staging/win-x64"
dotnet publish src/CartoLite.App -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -o $out
if ($LASTEXITCODE) { throw 'Publish failed' }
dotnet publish src/CartoLite.Cli -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -o $out
if ($LASTEXITCODE) { throw 'CLI publish failed' }
$licenses = New-Item -ItemType Directory -Force "$out/licenses"
Copy-Item THIRD-PARTY.txt $out
Copy-Item licenses/Carto.txt "$licenses/Carto.txt"
$assets = Get-Content src/CartoLite.App/obj/project.assets.json -Raw -Encoding UTF8 | ConvertFrom-Json
$packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
foreach ($package in 'microsoft.netcore.app.runtime.win-x64/10.0.16','microsoft.windowsdesktop.app.runtime.win-x64/10.0.16','skiasharp/3.119.1','skiasharp.nativeassets.win32/3.119.1') {
    $folder = New-Item -ItemType Directory -Force "$licenses/$package"
    Get-ChildItem "$packages/$package/*" -Include 'LICENSE*','*NOTICES*' | Copy-Item -Destination $folder
}
foreach ($file in 'CartoLite.exe','cartolite-cli.exe','cartolite-cli.runtimeconfig.json','coreclr.dll','libSkiaSharp.dll','styles/default.json','styles/poi.json',
    'fonts/NotoSans-Regular.ttf','fonts/NotoSans-Bold.ttf','fonts/NotoSansCJKjp-Regular.otf',
    'fonts/NotoSansCJKjp-Bold.otf','fonts/OFL.txt','symbols/oneway.svg','symbols/bus_stop.svg') {
    if (!(Test-Path "$out/$file")) { throw "Missing $file" }
}
foreach ($folder in 'poi','patterns') {
    foreach ($file in Get-ChildItem "assets/$folder" -File) {
        if ((Get-FileHash $file.FullName).Hash -ne (Get-FileHash "$out/$folder/$($file.Name)").Hash) {
            throw "Incorrect asset $file"
        }
    }
}
tar.exe -a -cf "artifacts/$packageName.zip" -C $staging win-x64
if ($LASTEXITCODE) { throw 'Archive failed' }
