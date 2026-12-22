$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'src\CodexQuota\CodexQuota.csproj'
$output = Join-Path $root 'artifacts\v2-preview'
$intermediate = Join-Path $root 'artifacts\build-preview-5'
$package = Join-Path $intermediate 'package'
$name = 'CodexQuota-net8-x64-v2.0-preview.5.exe'
$target = Join-Path $output $name

foreach ($path in @((Join-Path $root 'artifacts'), $output, $intermediate, $package, $target)) {
    if ((Test-Path -LiteralPath $path) -and
        ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing linked build path: $path"
    }
}

if (Test-Path -LiteralPath $target) {
    throw "Preview already exists. Close it from the tray and move it before rebuilding: $target"
}

dotnet publish $project `
    -c Release -r win-x64 --self-contained false `
    -p:Version=2.0.0-preview.5 -p:QuotaPreview=true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:EnableCompressionInSingleFile=false -p:NuGetAudit=false `
    --artifacts-path $intermediate -o $package

if ($LASTEXITCODE -ne 0) { throw "Preview build failed: $LASTEXITCODE" }
$file = Get-Item -LiteralPath (Join-Path $package 'CodexQuota.exe')
if ($file.Length -eq 0 -or $file.VersionInfo.ProductVersion -notlike '2.0.0-preview.5*' -or
    (Get-ChildItem -LiteralPath $package -File -Filter '*.dll')) {
    throw 'Unexpected preview version or package contents.'
}
[IO.Directory]::CreateDirectory($output) | Out-Null
[IO.File]::Copy($file.FullName, $target, $false)
Write-Host "Created preview: $target"
