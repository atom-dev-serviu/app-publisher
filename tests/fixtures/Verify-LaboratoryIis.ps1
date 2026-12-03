# Disposable CI infrastructure only. No applications are built, copied or started.
param([Parameter(Mandatory=$true)][string]$PublisherDll)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'This fixture is restricted to disposable Windows GitHub Actions runners.'
}

$featureNames = @('Web-Server','Web-Scripting-Tools')
$missing = @(Get-WindowsFeature -Name $featureNames | Where-Object { -not $_.Installed } | ForEach-Object { $_.Name })
if ($missing.Count -ne 0) {
    $result = Install-WindowsFeature -Name $missing -IncludeManagementTools
    if (-not $result.Success -or $result.RestartNeeded -eq 'Yes') {
        throw 'IIS test prerequisite could not be installed without restarting the runner.'
    }
}
Start-Service WAS
Start-Service W3SVC
$dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
Add-Type -Path $dll
$publisher = (Resolve-Path -LiteralPath $PublisherDll).Path
$suffix = [Guid]::NewGuid().ToString('N').Substring(0,8)
$profile = "ci-lab-$suffix"
$other = "ci-conflict-$suffix"
$root = Join-Path $env:SystemDrive "inetpub\applab-$suffix"
$conflictingRoot = Join-Path $env:SystemDrive "inetpub\applab-conflict-$suffix"
$source = Join-Path $env:RUNNER_TEMP "composition-$suffix"
$siteNames = @("AppPublisher-Lab-$profile-app-a","AppPublisher-Lab-$profile-app-b")
$firstPort = 42170

New-Item -ItemType Directory -Path (Join-Path $source 'AppHost'), (Join-Path $source 'apps\a'), (Join-Path $source 'apps\b') | Out-Null
Set-Content -LiteralPath (Join-Path $source 'apps\a\A.Hosting.csproj') -Value '<Project Sdk="Microsoft.NET.Sdk.Web" />'
Set-Content -LiteralPath (Join-Path $source 'apps\b\B.Hosting.csproj') -Value '<Project Sdk="Microsoft.NET.Sdk.Web" />'
Set-Content -LiteralPath (Join-Path $source 'AppHost\AppHost.csproj') -Value @'
<Project Sdk="Aspire.AppHost.Sdk/13.6.5">
  <ItemGroup>
    <ProjectReference Include="../apps/a/A.Hosting.csproj" />
    <ProjectReference Include="../apps/b/B.Hosting.csproj" />
  </ItemGroup>
</Project>
'@
Set-Content -LiteralPath (Join-Path $source 'AppHost\AppHost.cs') -Value @'
using Projects;
var builder = DistributedApplication.CreateBuilder(args);
var a = builder.AddProject<A_Hosting>("app-a").WithHttpHealthCheck("/readyz");
builder.AddProject<B_Hosting>("app-b").WaitFor(a).WithHttpHealthCheck("/healthz");
builder.Build().Run();
'@

# Capture the existing IIS configuration, excluding only fixture-owned resources.
$beforeManager = [Microsoft.Web.Administration.ServerManager]::new()
try {
    $beforeSites = @($beforeManager.Sites | ForEach-Object { $_.Name } | Sort-Object)
    $beforePools = @($beforeManager.ApplicationPools | ForEach-Object { $_.Name } | Sort-Object)
} finally { $beforeManager.Dispose() }

function Invoke-Publisher([bool]$expectedSuccess, [string[]]$command) {
    & dotnet $publisher @command
    if (($LASTEXITCODE -eq 0) -ne $expectedSuccess) {
        throw "Unexpected Publisher exit code: $LASTEXITCODE"
    }
}
$command = @('lab','bootstrap',$profile,'example/composition',$source,$root,[string]$firstPort)
try {
    Invoke-Publisher $true $command
    if (Test-Path -LiteralPath $root) { throw 'Preview created directories.' }
    $previewManager = [Microsoft.Web.Administration.ServerManager]::new()
    try {
        if (@($previewManager.Sites | ForEach-Object Name | Sort-Object) -join '|' -ne ($beforeSites -join '|')) {
            throw 'Preview modified IIS sites.'
        }
    } finally { $previewManager.Dispose() }

    Invoke-Publisher $true ($command + @('--apply'))
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    try {
        foreach ($siteName in $siteNames) {
            $web = $manager.Sites[$siteName]
            $pool = $manager.ApplicationPools[$siteName]
            if ($null -eq $web -or $null -eq $pool) { throw "Missing site/pool $siteName" }
            if ($web.State -eq 'Started' -or $web.ServerAutoStart -or $pool.AutoStart -or $pool.ManagedRuntimeVersion -ne '') {
                throw "Unexpected startup configuration: $siteName"
            }
            $virtual = $web.Applications['/'].VirtualDirectories['/']
            if (@(Get-ChildItem -LiteralPath $virtual.PhysicalPath -Force).Count -ne 0) { throw 'Application destination not empty.' }
            $expectedPort = if ($siteName.EndsWith('-app-a')) { $firstPort } else { $firstPort + 1 }
            if ($web.Bindings.Count -ne 1 -or $web.Bindings[0].BindingInformation -ne ('127.0.0.1:{0}:' -f $expectedPort)) {
                throw 'Unexpected HTTP binding.'
            }
            if ($web.Applications['/'].ApplicationPoolName -ne $siteName -or
                $pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity') {
                throw 'Unexpected application pool assignment.'
            }
        }
        $afterSites = @($manager.Sites | ForEach-Object { $_.Name } | Where-Object { $_ -notin $siteNames } | Sort-Object)
        $afterPools = @($manager.ApplicationPools | ForEach-Object { $_.Name } | Where-Object { $_ -notin $siteNames } | Sort-Object)
        if (($afterSites -join '|') -ne ($beforeSites -join '|') -or ($afterPools -join '|') -ne ($beforePools -join '|')) {
            throw 'Pre-existing IIS inventory changed.'
        }
    } finally { $manager.Dispose() }

    Invoke-Publisher $true @('profile','get',$profile)
    $bindings = & dotnet $publisher profile bindings $profile Staging
    if ($LASTEXITCODE -ne 0 -or @($bindings).Count -ne 2) { throw 'Expected exactly two registered bindings.' }
    Invoke-Publisher $false ($command + @('--apply'))
    Invoke-Publisher $false @('lab','bootstrap',$other,'example/composition',$source,$conflictingRoot,[string]$firstPort,'--apply')
    if (Test-Path -LiteralPath $conflictingRoot) { throw 'A port conflict modified the filesystem.' }
    Write-Host 'Verified real empty IIS laboratory creation, preview and conflict rejection.'
} finally {
    # The runner is disposable. Remove only the fixture's uniquely named IIS objects.
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    try {
        foreach ($siteName in $siteNames) {
            $web = $manager.Sites[$siteName]
            if ($null -ne $web) { $manager.Sites.Remove($web) }
            $pool = $manager.ApplicationPools[$siteName]
            if ($null -ne $pool) { $manager.ApplicationPools.Remove($pool) }
        }
        $manager.CommitChanges()
    } finally { $manager.Dispose() }
}
