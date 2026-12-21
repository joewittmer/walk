[CmdletBinding()]
param(
    [Parameter()]
    [ValidatePattern('^\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$')]
    [string] $Version,

    [Parameter()]
    [string] $PublishDirectory,

    [Parameter()]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

$repositoryDirectory = Split-Path -Parent $PSScriptRoot
$sdks = if (Get-Command 'dotnet' -ErrorAction SilentlyContinue) { & dotnet --list-sdks } else { @() }
if (-not ($sdks -match '^(1\d|[2-9]\d)\.')) {
    throw 'walk needs the .NET 10 SDK or later to build. Install it from https://dotnet.microsoft.com/download and try again.'
}
if (-not $Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repositoryDirectory 'Directory.Build.props'))).Project.PropertyGroup.Version
}
$publishDirectoryProvided = -not [string]::IsNullOrWhiteSpace($PublishDirectory)
if (-not $PublishDirectory) {
    $PublishDirectory = Join-Path $repositoryDirectory 'artifacts\publish\win-x64'
}
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repositoryDirectory 'artifacts\installer'
}

$publishDirectoryPath = [System.IO.Path]::GetFullPath($PublishDirectory)
$outputDirectoryPath = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not $publishDirectoryProvided) {
    foreach ($project in 'Walk.App', 'Walk.Cli') {
        & dotnet publish (Join-Path $repositoryDirectory "src\$project\$project.csproj") `
            --configuration Release `
            --runtime win-x64 `
            --self-contained `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:DebugType=embedded `
            -p:Version=$Version `
            --output $publishDirectoryPath
        if ($LASTEXITCODE -ne 0) {
            throw "$project publish failed with exit code $LASTEXITCODE."
        }
    }
}

foreach ($executable in 'walk.exe', 'walk-cli.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDirectoryPath $executable) -PathType Leaf)) {
        throw "Published executable not found: $(Join-Path $publishDirectoryPath $executable)"
    }
}

New-Item -ItemType Directory -Force -Path $outputDirectoryPath | Out-Null

$compilerCommand = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
$compilerCandidates = @(
    if ($compilerCommand) { $compilerCommand.Source }
    Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'
    Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe'
    Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
)
$compiler = $compilerCandidates |
    Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } |
    Select-Object -First 1
if (-not $compiler) {
    throw 'ISCC.exe was not found. Install Inno Setup 6 or 7 and try again.'
}

$scriptPath = Join-Path $PSScriptRoot 'walk.iss'
$versionCore = ($Version -split '[-+]')[0]
$versionInfo = if (($versionCore -split '\.').Count -eq 3) { "$versionCore.0" } else { $versionCore }
& $compiler `
    "/DMyAppVersion=$Version" `
    "/DMyAppVersionInfo=$versionInfo" `
    "/DMyPublishDir=$publishDirectoryPath" `
    "/DMyOutputDir=$outputDirectoryPath" `
    $scriptPath
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup failed with exit code $LASTEXITCODE."
}
