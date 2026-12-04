# Disposable, elevated Windows CI only. Never invoked on Serviu infrastructure.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Standalone IIS E2E is restricted to disposable Windows GitHub Actions runners.'
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Standalone IIS fixture requires an elevated disposable runner.'
}

$missing = @(Get-WindowsFeature -Name @('Web-Server','Web-Scripting-Tools') |
    Where-Object { -not $_.Installed } | ForEach-Object { $_.Name })
if ($missing.Count -gt 0) {
    $installed = Install-WindowsFeature -Name $missing -IncludeManagementTools
    if (-not $installed.Success -or $installed.RestartNeeded -eq 'Yes') {
        throw 'Standalone IIS fixture prerequisites unavailable.'
    }
}
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$module = Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
$runtimes = if (Test-Path -LiteralPath $dotnet) { & $dotnet --list-runtimes } else { @() }
if (-not (Test-Path -LiteralPath $module) -or
    -not ($runtimes -match '^Microsoft.AspNetCore.App 10\.') -or
    -not ($runtimes -match '^Microsoft.NETCore.App 10\.')) {
    # Official 10.0.15 hosting bundle and the SHA-512 already established
    # by the prior disposable runner fixture. Never installed by Publisher.
    $installer = Join-Path $env:RUNNER_TEMP 'dotnet-hosting-10.0.15-win.exe'
    if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.15/dotnet-hosting-10.0.15-win.exe' -OutFile $installer
    }
    $expected = '48dd82516cae1296fe8e6e6c0fbeb4a00033951966373bc1e8309ecd1e02f9f344db701dadb2344568d7ae86ef968439a4708fef5df3cf742d207cf585b5bf5e'
    if ((Get-FileHash -Algorithm SHA512 -LiteralPath $installer).Hash -ne $expected) {
        throw 'Official hosting bundle SHA-512 does not match the fixture pin.'
    }
    if ((Get-AuthenticodeSignature -FilePath $installer).Status -ne 'Valid') {
        throw 'Official hosting bundle signature is invalid.'
    }
    $installation = Start-Process -FilePath $installer -ArgumentList '/quiet','/norestart','OPT_NO_X86=1' -Wait -PassThru
    if ($installation.ExitCode -ne 0) { throw 'Hosting bundle fixture installation failed.' }
    # Keep the verified installer in RUNNER_TEMP for actions/cache/save.
    # The signature and pinned hash are validated on every reuse.
    Stop-Service WAS -Force
}
Start-Service WAS
Start-Service W3SVC
try {
    $env:APP_PUBLISHER_TEST_IIS_EXECUTION = 'true'
    & dotnet run --project tests/Publisher.StandaloneTests -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Standalone real IIS E2E test run failed.' }
} finally {
    Remove-Item Env:APP_PUBLISHER_TEST_IIS_EXECUTION -ErrorAction SilentlyContinue
}
