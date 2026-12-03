# Disposable CI only. Local fixture capabilities are never exposed by the production CLI.
param([Parameter(Mandatory=$true)][string]$TestProject)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'This fixture is restricted to disposable Windows GitHub Actions runners.'
}
$featureNames = @('Web-Server','Web-Scripting-Tools')
$missing = @(Get-WindowsFeature -Name $featureNames | Where-Object { -not $_.Installed } | ForEach-Object { $_.Name })
if ($missing.Count -ne 0) {
    $result = Install-WindowsFeature -Name $missing -IncludeManagementTools
    if (-not $result.Success -or $result.RestartNeeded -eq 'Yes') { throw 'IIS prerequisites unavailable.' }
}
Start-Service WAS
Start-Service W3SVC
$env:APP_PUBLISHER_TEST_IIS = 'true'
try {
    & dotnet run --project $TestProject -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'IIS integration test run failed.' }
} finally { Remove-Item Env:APP_PUBLISHER_TEST_IIS -ErrorAction SilentlyContinue }
exit 0
