#requires -Version 7.0
param([switch]$PortableOnly, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDDISABLENODEREUSE = '1'
function Assert-ToolSuccess([string]$name) {
    if ($LASTEXITCODE -ne 0) { throw "$name exited with code $LASTEXITCODE" }
}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $project = 'src\CBSharp\CBSharp.csproj'
    $version = ([xml](Get-Content -Raw -LiteralPath $project)).Project.PropertyGroup.Version
    $base = "CBSharp-$version"
    $folder = "dist\$base-portable-win-x64"
    $zip = "$folder.zip"
    $msi = "dist\$base-setup-win-x64.msi"
    $wix = '.\artifacts\tools\wix.exe'
    $extra = @()
    if ($Offline) {
        $cache = $env:NUGET_PACKAGES ?? "$env:USERPROFILE\.nuget\packages"
        $extra = @('--source', $cache, '-p:NuGetAudit=false')
    }

    dotnet build .\tests\CBSharp.Tests.csproj -c Release -p:UseSharedCompilation=false @extra
    Assert-ToolSuccess 'Build'
    dotnet .\tests\bin\Release\net10.0-windows\CBSharp.Tests.dll
    Assert-ToolSuccess 'Tests'
    dotnet .\tests\bin\Release\net10.0-windows\CBSharp.Tests.dll --vault
    Assert-ToolSuccess 'Pass Safe tests'

    # Keep the developer's local checkout path out of embedded debug information.
    $map = "-p:PathMap=$((Get-Location).Path)=/_/CBSharp"
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:UseSharedCompilation=false $map @extra -o $folder
    Assert-ToolSuccess 'Portable publish'
    $assets = Get-Content -Raw -LiteralPath 'src\CBSharp\obj\project.assets.json' | ConvertFrom-Json -AsHashtable
    $packs = $assets.project.frameworks.Values | ForEach-Object { $_.downloadDependencies }
    # Keep the existing three-file layout expected by the portable updater.
    $licenses = @('Clipboard#', (Get-Content -LiteralPath 'LICENSE' -Raw -Encoding utf8), '')
    $licenses += foreach ($name in 'Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64') {
        $item = $packs | Where-Object name -eq $name | Select-Object -First 1
        $runtimeVersion = $item.version.TrimStart('[').Split(',')[0]
        $runtime = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ "$name\$runtimeVersion" } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (!$runtime) { throw "Missing runtime notices for $name" }
        "$name $runtimeVersion"
        Get-ChildItem -LiteralPath $runtime -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$' | ForEach-Object {
            Get-Content -Raw -LiteralPath $_.FullName
        }
    }
    $licenses += @('', 'Onest 2.001', (Get-Content -LiteralPath 'src\CBSharp\Assets\Onest\OFL.txt' -Raw -Encoding utf8))
    $licenses | Set-Content -LiteralPath "$folder\DOTNET-NOTICES.txt" -Encoding utf8
    Copy-Item -LiteralPath README.txt -Destination "$folder\README.txt" -Force
    # Deliberately whitelist only release files. Never distribute a local Data directory.
    $files = @("$folder\CBSharp.exe", "$folder\README.txt", "$folder\DOTNET-NOTICES.txt")
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force -CompressionLevel Fastest
    $deliverables = @($zip) + $files
    if (!$PortableOnly) {
        if (!(Test-Path -LiteralPath $wix)) {
            if ($Offline) { throw 'WiX is missing. Run once online or specify -PortableOnly.' }
            dotnet tool install wix --version 4.0.6 --tool-path .\artifacts\tools --source https://api.nuget.org/v3/index.json --allow-roll-forward
            Assert-ToolSuccess 'WiX tool'
        }
        foreach ($culture in @('ru-RU','en-US')) {
            $page = if ($culture -eq 'ru-RU') { 1251 } else { 1252 }
            $output = if ($culture -eq 'ru-RU') { $msi } else { "dist\$base-setup-en-win-x64.msi" }
            & $wix build .\build\CBSharp.wxs -arch x64 -d "Version=$version" -d "PublishDir=$folder" -d "Page=$page" -loc ".\build\$culture.wxl" -culture $culture -pdbtype none -o $output
            Assert-ToolSuccess "Installer $culture"
            $deliverables += $output
        }
    }
    $hashes = foreach ($file in $deliverables) {
        $entry = Get-FileHash -LiteralPath $file -Algorithm SHA256
        "$($entry.Hash)  $($file.Substring(5))"
    }
    $hashes | Set-Content -LiteralPath 'dist\SHA256SUMS.txt' -Encoding utf8
    $hashes
} finally { Pop-Location }
