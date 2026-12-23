param([string]$RuntimeVersion='9.0.23')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version=([xml](Get-Content (Join-Path $root 'NVBroadcastSwitcher.csproj') -Raw)).Project.PropertyGroup.Version
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Project version is missing or invalid.'}
$dist=Join-Path $root 'dist'
$stage=Join-Path $dist "release-v$version-win-x64"
$zip=Join-Path $dist "NVBroadcastSwitcher-v$version-win-x64.zip"
if((Test-Path $stage)||(Test-Path $zip)){throw 'Release output already exists. Choose a fresh version or move the previous output intentionally.'}
New-Item -ItemType Directory -Path $dist -Force|Out-Null
dotnet publish (Join-Path $root 'NVBroadcastSwitcher.csproj') -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=$RuntimeVersion -p:DebugType=None -p:DebugSymbols=false --source https://api.nuget.org/v3/index.json -o $stage
if($LASTEXITCODE -ne 0){throw 'Publish failed.'}
$exe=Join-Path $stage 'NVBroadcastSwitcher.exe'
if(!(Test-Path $exe)){throw 'Release executable missing.'}
$test=Start-Process -FilePath $exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if($test.ExitCode -ne 0){throw "Self-contained executable tests failed (exit $($test.ExitCode))."}
foreach($file in @('README.md','CONTRIBUTING.md','CHANGELOG.md','DESIGN.md','ROADMAP.md')){Copy-Item -LiteralPath (Join-Path $root $file) -Destination $stage}
$nuget=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $env:USERPROFILE '.nuget\packages'}
$net=Join-Path $nuget "microsoft.netcore.app.runtime.win-x64\$RuntimeVersion"
$desk=Join-Path $nuget "microsoft.windowsdesktop.app.runtime.win-x64\$RuntimeVersion"
$notices=Join-Path $stage 'runtime-notices';New-Item -ItemType Directory -Path $notices|Out-Null
Copy-Item -LiteralPath "$net\LICENSE.TXT" -Destination "$notices\dotnet-runtime-LICENSE.txt"
Copy-Item -LiteralPath "$net\THIRD-PARTY-NOTICES.TXT" -Destination "$notices\dotnet-THIRD-PARTY-NOTICES.txt"
Copy-Item -LiteralPath "$desk\LICENSE" -Destination "$notices\dotnet-desktop-LICENSE.txt"
$bad=Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object Name -Match '^(settings\.json|.*\.local\.json|gateway\.json)$|\.pdb$'
if($bad){throw 'Unexpected private configuration or symbols in the release.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256","$hash  $([IO.Path]::GetFileName($zip))"+[Environment]::NewLine)
$archive=[IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach($file in @('NVBroadcastSwitcher.exe','NVBroadcastSwitcher.dll','coreclr.dll','hostfxr.dll','PresentationFramework.Fluent.dll','README.md','runtime-notices/dotnet-THIRD-PARTY-NOTICES.txt')){
        if(!$archive.Entries.Where({$_.FullName.Replace('\','/') -eq $file},'First')){throw "Missing required archive entry: $file"}
    }
    if($archive.Entries | Where-Object FullName -Match '(^|/|\\)(settings\.json|gateway\.json)$|\.pdb$'){throw 'Unexpected private file in ZIP'}
    "Archive entries: $($archive.Entries.Count)"
}finally{$archive.Dispose()}
Get-Item $zip,"$zip.sha256"|Select Name,Length
"SHA256: $hash"