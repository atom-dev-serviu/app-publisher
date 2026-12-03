# Disposable CI only. Local fixture capabilities are never exposed by the production CLI.
param([Parameter(Mandatory=$true)][string]$TestProject, [switch]$ExecuteApplications)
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
# The runner is disposable; never install the Hosting Bundle in Publisher itself.
# Pin the official 10.0.15 release and its published SHA-512.
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$module = Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
$runtimes = if (Test-Path -LiteralPath $dotnet) { & $dotnet --list-runtimes } else { @() }
if ($ExecuteApplications -and (-not (Test-Path -LiteralPath $module) -or -not ($runtimes -match '^Microsoft.AspNetCore.App 10\.') -or
    -not ($runtimes -match '^Microsoft.NETCore.App 10\.'))) {
    $installer = Join-Path $env:RUNNER_TEMP 'dotnet-hosting-10.0.15-win.exe'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.15/dotnet-hosting-10.0.15-win.exe' -OutFile $installer
    if ((Get-FileHash -Algorithm SHA512 -LiteralPath $installer).Hash -ne '48dd82516cae1296fe8e6e6c0fbeb4a00033951966373bc1e8309ecd1e02f9f344db701dadb2344568d7ae86ef968439a4708fef5df3cf742d207cf585b5bf5e') {
        throw 'Hosting Bundle SHA-512 mismatch.'
    }
    if ((Get-AuthenticodeSignature -FilePath $installer).Status -ne 'Valid') {
        throw 'Hosting Bundle signature is not valid.'
    }
    $process = Start-Process -FilePath $installer -ArgumentList '/quiet','/norestart','OPT_NO_X86=1' -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Hosting Bundle installation failed: $($process.ExitCode)" }
    Remove-Item -LiteralPath $installer
    Stop-Service WAS -Force
}
Start-Service WAS
Start-Service W3SVC
$env:APP_PUBLISHER_TEST_IIS = 'true'
$certificate = $null
$publicCertificate = $null
try {
    if ($ExecuteApplications) {
        $env:APP_PUBLISHER_TEST_IIS_EXECUTION = 'true'
        # Trust only the newly generated public certificate on this disposable runner.
        # No private key is exported. Publisher itself never installs trust.
        $certificate = New-SelfSignedCertificate -Type SSLServerAuthentication -DnsName 'localhost' -CertStoreLocation 'Cert:\LocalMachine\My' -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1) -FriendlyName 'Disposable App Publisher TLS fixture'
        $publicCertificate = Join-Path $env:RUNNER_TEMP ('publisher-tls-' + $certificate.Thumbprint + '.cer')
        Export-Certificate -Cert $certificate -FilePath $publicCertificate | Out-Null
        Import-Certificate -FilePath $publicCertificate -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
        $env:APP_PUBLISHER_TEST_TLS_THUMBPRINT = $certificate.Thumbprint
    }
    & dotnet run --project $TestProject -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'IIS integration test run failed.' }
} finally {
    Remove-Item Env:APP_PUBLISHER_TEST_IIS -ErrorAction SilentlyContinue
    Remove-Item Env:APP_PUBLISHER_TEST_IIS_EXECUTION -ErrorAction SilentlyContinue
    Remove-Item Env:APP_PUBLISHER_TEST_TLS_THUMBPRINT -ErrorAction SilentlyContinue
    if ($null -ne $certificate) {
        Remove-Item -LiteralPath ('Cert:\LocalMachine\Root\' + $certificate.Thumbprint) -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath ('Cert:\LocalMachine\My\' + $certificate.Thumbprint) -DeleteKey -ErrorAction SilentlyContinue
    }
    if ($null -ne $publicCertificate) { Remove-Item -LiteralPath $publicCertificate -ErrorAction SilentlyContinue }
}
exit 0
