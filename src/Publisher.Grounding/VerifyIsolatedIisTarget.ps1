$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$phase = 'parse'
$manager = $null
try {
    $target = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $phase = 'load IIS administration'
    Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $phase = 'local configuration'
    if ([bool]$manager.GetRedirectionConfiguration().GetSection('configurationRedirection').Attributes['enabled'].Value) {
        throw 'Shared IIS configuration is unsupported.'
    }
    $phase = 'dedicated site and pool'
    $site = $manager.Sites[[string]$target.Site]
    $pool = $manager.ApplicationPools[[string]$target.Pool]
    if ($null -eq $site -or $null -eq $pool -or $site.Applications.Count -ne 1 -or
        $site.Applications['/'].ApplicationPoolName -ne $target.Pool -or
        $site.Applications['/'].VirtualDirectories.Count -ne 1) { throw 'Unexpected site topology.' }
    $members = @($manager.Sites | ForEach-Object { $_.Applications } | Where-Object { $_.ApplicationPoolName -eq $target.Pool })
    if ($members.Count -ne 1) { throw 'Unexpected pool membership.' }
    $phase = 'binding and auto-start'
    if ($site.Bindings.Count -ne 1 -or $site.Bindings[0].Protocol -ne 'http' -or
        $site.Bindings[0].BindingInformation -ne ('127.0.0.1:{0}:' -f $target.Port) -or
        $site.ServerAutoStart -or $pool.AutoStart) { throw 'Unexpected binding or auto-start.' }
    foreach ($otherSite in $manager.Sites) {
        if ($otherSite.Name -eq $site.Name) { continue }
        foreach ($binding in $otherSite.Bindings) {
            if ($binding.Protocol -eq 'http' -and $null -ne $binding.EndPoint -and $binding.EndPoint.Port -eq $target.Port) {
                throw 'Another HTTP site claims the same local port.'
            }
        }
    }
    $phase = 'physical path'
    function Canonical([string]$value) {
        $expanded = [Environment]::ExpandEnvironmentVariables($value)
        if ($expanded -notmatch '^[A-Za-z]:\\' -or $expanded.Contains('%')) { throw 'Unresolved path.' }
        return [IO.Path]::GetFullPath($expanded).TrimEnd('\')
    }
    $path = Canonical $site.Applications['/'].VirtualDirectories['/'].PhysicalPath
    if ($path -ne (Canonical ([string]$target.Path))) { throw 'Changed physical path.' }
    $phase = 'foreign virtual directories'
    foreach ($otherSite in $manager.Sites) {
        foreach ($app in $otherSite.Applications) {
            foreach ($virtual in $app.VirtualDirectories) {
                if ($otherSite.Name -eq $target.Site -and $app.Path -eq '/' -and $virtual.Path -eq '/') { continue }
                $other = Canonical $virtual.PhysicalPath
                if (($path + '\').StartsWith($other + '\',[StringComparison]::OrdinalIgnoreCase) -or
                    ($other + '\').StartsWith($path + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Overlapping IIS path.' }
            }
        }
    }
    $phase = 'site pool and worker state'
    $expected = if ($target.Stopped) { 'Stopped' } else { 'Started' }
    $workers = @($manager.WorkerProcesses | Where-Object { $_.AppPoolName -eq $target.Pool })
    if ($site.State.ToString() -ne $expected -or $pool.State.ToString() -ne $expected -or
        ($target.Stopped -and $workers.Count -ne 0) -or ($target.RequireWorker -and $workers.Count -eq 0)) {
        throw 'Unexpected IIS worker state.'
    }
    [Console]::Out.WriteLine('IIS_TARGET_VERIFIED')
} catch {
    # Fixed stage identifiers, no IIS configuration values or raw error messages.
    [Console]::Error.WriteLine(('IIS target observation failed: {0}' -f $phase))
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
