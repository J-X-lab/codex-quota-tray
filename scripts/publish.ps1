$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $projectRoot 'src\CodexQuota\CodexQuota.csproj'
$output = Join-Path $projectRoot 'dist'
$expectedPrefix = $projectRoot.TrimEnd('\') + '\'

if (-not $output.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clear output outside the project: $output"
}

if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}

dotnet publish $project -c Release -r win-x64 --self-contained true -o $output

$executable = Join-Path $output 'CodexQuota.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Publish failed: $executable was not created."
}

$runtimeDlls = @(Get-ChildItem -LiteralPath $output -Filter '*.dll' -File)
if ($runtimeDlls.Count -ne 0) {
    $names = $runtimeDlls.Name -join ', '
    throw "Publish is not self-contained as a single file; unexpected DLLs: $names"
}

Write-Host "Published single-file application: $executable"
