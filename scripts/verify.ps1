$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $projectRoot 'CodexQuota.sln'
$project = Join-Path $projectRoot 'src\CodexQuota\CodexQuota.csproj'
$output = [System.IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts\verify'))
$expectedPrefix = $projectRoot.TrimEnd('\') + '\'

if (-not $output.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clear verification output outside the project: $output"
}

if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}

dotnet test $solution -c Release -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) {
    throw "Tests failed with exit code $LASTEXITCODE."
}

dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    --no-restore `
    -p:NuGetAudit=false `
    -o $output
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE."
}

$executable = Join-Path $output 'CodexQuota.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Verification failed: $executable was not created."
}

$runtimeDlls = @(Get-ChildItem -LiteralPath $output -Filter '*.dll' -File)
if ($runtimeDlls.Count -ne 0) {
    $names = $runtimeDlls.Name -join ', '
    throw "Verification failed: unexpected DLLs were published: $names"
}

Write-Host "Verification passed: tests and isolated single-file publish at $executable"
