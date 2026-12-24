param(
    [ValidatePattern('^\d+\.\d+\.\d+(-preview\.\d+)?$')]
    [string] $Version = '2.0.0-preview.13',
    [ValidatePattern('^[A-Za-z0-9-]+/[A-Za-z0-9_-][A-Za-z0-9_.-]*$')]
    [string] $ReleaseRepository = 'J-X-lab/codex-quota-tray'
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'src\CodexQuota\CodexQuota.csproj'
$artifacts = Join-Path $root 'artifacts'
$releases = Join-Path $artifacts 'releases'
$output = Join-Path $releases "v$Version"
$preview = ($Version -match '-preview\.').ToString().ToLowerInvariant()

foreach ($path in @($artifacts, $releases, $output)) {
    if ((Test-Path -LiteralPath $path) -and
        ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing linked output: $path"
    }
}
if (Test-Path -LiteralPath $output) { throw "Release directory already exists: $output" }

$work = Join-Path $artifacts ("build-release-" + [Guid]::NewGuid().ToString('N'))
foreach ($portable in @('false', 'true')) {
    $build = Join-Path $work $portable
    $package = Join-Path $build 'package'
    dotnet publish $project -c Release -r win-x64 --self-contained $portable `
        "-p:Version=$Version" "-p:QuotaPreview=$preview" "-p:QuotaReleaseRepository=$ReleaseRepository" `
        -p:PublishSingleFile=true "-p:IncludeNativeLibrariesForSelfExtract=$portable" `
        "-p:EnableCompressionInSingleFile=$portable" -p:NuGetAudit=false `
        --disable-build-servers --artifacts-path $build -o $package
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $LASTEXITCODE" }
    $file = Get-Item -LiteralPath (Join-Path $package 'CodexQuota.exe')
    if ($file.Length -eq 0 -or $file.VersionInfo.ProductVersion.Split('+')[0] -ne $Version -or
        (Get-ChildItem -LiteralPath $package -Filter '*.dll' -File)) {
        throw 'Unexpected version or package contents.'
    }
}

[IO.Directory]::CreateDirectory($output) | Out-Null
[IO.File]::Copy((Join-Path $work 'false\package\CodexQuota.exe'), (Join-Path $output 'CodexQuota-net8-x64.exe'), $false)
[IO.File]::Copy((Join-Path $work 'true\package\CodexQuota.exe'), (Join-Path $output 'CodexQuota.exe'), $false)
Write-Host "Local packages for $ReleaseRepository release v$Version"
Get-ChildItem -LiteralPath $output -File | Select-Object FullName, Length
