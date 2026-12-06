$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$stage = 'preflight'
$manager = $null
try {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'An elevated terminal is required.'
    }
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'IIS management components are unavailable.' }
    Add-Type -Path $dll
    $request = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetFullPath([string]$request.Root).TrimEnd('\')
    $targets = @($request.Targets)
    if ($targets.Count -eq 0 -or -not (Test-Path -LiteralPath $root -PathType Container)) {
        throw 'An existing installation root and nonempty target set are required.'
    }
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $redirection = $manager.GetRedirectionConfiguration().GetSection('configurationRedirection')
    if ([bool]$redirection.Attributes['enabled'].Value) {
        throw 'Shared IIS configuration is unsupported.'
    }
    $names = @{}
    $expectedSites = @()
    foreach ($target in $targets) {
        $name = [string]$target.SiteName
        $path = [IO.Path]::GetFullPath([string]$target.Path).TrimEnd('\')
        $port = [int]$target.Port
        $scheme = [string]$target.Scheme
        if ($name -cnotmatch '^[a-z0-9-]{1,64}$' -or $names.ContainsKey($name) -or
            $scheme -notin @('http','https') -or $port -lt 1024 -or $port -gt 65535 -or
            [IO.Directory]::GetParent($path).FullName -ne $root -or
            [IO.Path]::GetFileName($path) -cne $name) {
            throw 'Invalid, duplicated or foreign standalone IIS target.'
        }
        if (-not (Test-Path -LiteralPath $path -PathType Container)) {
            throw 'Expected installation directory does not exist.'
        }
        for ($ancestor = [IO.DirectoryInfo]::new($path); $null -ne $ancestor; $ancestor = $ancestor.Parent) {
            if ($ancestor.Exists -and ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'A linked installation path cannot be modified.'
            }
        }
        $site = $manager.Sites[$name]
        $pool = $manager.ApplicationPools[$name]
        if ($null -eq $site -or $null -eq $pool) {
            throw 'Site or application pool missing.'
        }
        $app = $site.Applications['/']
        if ($null -eq $app -or $site.Applications.Count -ne 1 -or
            $app.VirtualDirectories.Count -ne 1 -or
            $app.ApplicationPoolName -cne $name -or
            $app.VirtualDirectories['/'].PhysicalPath -ine $path -or
            @($manager.Sites | ForEach-Object { $_.Applications } |
                Where-Object { $_.ApplicationPoolName -eq $name }).Count -ne 1) {
            throw 'The site or pool is no longer isolated.'
        }
        if ($site.ServerAutoStart -or $pool.AutoStart -or
            $site.State.ToString() -ne 'Started' -or
            $pool.State.ToString() -ne 'Started' -or
            [string]$pool.ManagedRuntimeVersion -ne '' -or
            $pool.ManagedPipelineMode.ToString() -ne 'Integrated' -or
            [bool]$pool.Enable32BitAppOnWin64 -or
            $pool.ProcessModel.IdentityType.ToString() -ne 'ApplicationPoolIdentity') {
            throw 'Unexpected startup state or pool configuration.'
        }
        if ($site.Bindings.Count -ne 1 -or $site.Bindings[0].Protocol -ne $scheme -or
            $site.Bindings[0].BindingInformation -ne ('127.0.0.1:{0}:' -f $port)) {
            throw 'IIS binding differs from verified standalone plan.'
        }
        if ($scheme -eq 'https') {
            $thumbprint = [string]$target.CertificateThumbprint
            if ($thumbprint -notmatch '^[0-9A-F]{40}$' -or
                $site.Bindings[0].CertificateStoreName -ne 'My' -or
                [int]$site.Bindings[0].SslFlags -ne 0 -or
                $null -eq $site.Bindings[0].CertificateHash -or
                [BitConverter]::ToString($site.Bindings[0].CertificateHash).Replace('-','') -ne $thumbprint) {
                throw 'HTTPS binding differs from verified certificate.'
            }
        }
        $names[$name] = $true
        $expectedSites += $name
    }
    # No changes are applied until every target has passed preflight.
    $stage = 'enable IIS automatic start'
    foreach ($name in $expectedSites) {
        $manager.Sites[$name].ServerAutoStart = $true
        $manager.ApplicationPools[$name].AutoStart = $true
    }
    $manager.CommitChanges()
    $manager.Dispose()
    $manager = $null
    $stage = 'verify persisted IIS auto start'
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    foreach ($name in $expectedSites) {
        $site = $manager.Sites[$name]
        $pool = $manager.ApplicationPools[$name]
        if ($null -eq $site -or $null -eq $pool -or
            -not $site.ServerAutoStart -or -not $pool.AutoStart -or
            $site.State.ToString() -ne 'Started' -or $pool.State.ToString() -ne 'Started') {
            throw 'IIS startup persistence could not be verified.'
        }
    }
    [Console]::Out.WriteLine('STANDALONE_IIS_AUTOSTART_ENABLED')
} catch {
    [Console]::Error.WriteLine('Standalone IIS startup finalization failed at ' + $stage)
    if ($env:GITHUB_ACTIONS -eq 'true' -and
        $env:APP_PUBLISHER_TEST_IIS_EXECUTION -eq 'true') {
        [Console]::Error.WriteLine('Synthetic fixture detail: ' + $_.Exception.ToString())
    }
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
