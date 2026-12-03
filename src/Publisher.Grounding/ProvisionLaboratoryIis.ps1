$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$stage = 'preflight'
$manager = $null
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Open the terminal as Administrator.'
    }

    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) {
        throw 'IIS management components are unavailable. Enable IIS Management Scripts and Tools.'
    }
    Add-Type -Path $dll
    $plan = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetFullPath([string]$plan.Root)
    $sites = @($plan.Sites)
    $thumbprint = [string]$plan.CertificateThumbprint
    $certificate = $null
    $protocol = 'http'
    if (-not [string]::IsNullOrEmpty($thumbprint)) {
        if ($thumbprint -notmatch '^[0-9A-F]{40}
    if ($sites.Count -eq 0 -or (Test-Path -LiteralPath $root)) {
        throw 'The laboratory root must not exist and the plan must not be empty.'
    }
    $parent = [IO.Directory]::GetParent($root)
    if ($null -eq $parent -or -not $parent.Exists) {
        throw 'The parent of the new laboratory root must already exist.'
    }
    for ($dir = $parent; $null -ne $dir; $dir = $dir.Parent) {
        if (($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Linked or junction ancestors are not allowed.'
        }
    }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -ne [IO.DriveType]::Fixed) {
        throw 'Laboratory storage must be on a local fixed volume.'
    }

    function Overlaps([string]$left, [string]$right) {
        $l = $left.TrimEnd('\') + '\'
        $r = $right.TrimEnd('\') + '\'
        return $l.StartsWith($r, [StringComparison]::OrdinalIgnoreCase) -or $r.StartsWith($l, [StringComparison]::OrdinalIgnoreCase)
    }

    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $redirection = $manager.GetRedirectionConfiguration().GetSection('configurationRedirection')
    if ([bool]$redirection.Attributes['enabled'].Value) {
        throw 'Shared IIS configuration is enabled. Local laboratory provisioning is not allowed.'
    }
    $names = @{}
    $ports = @{}
    $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port })
    foreach ($existing in $manager.Sites) {
        foreach ($app in $existing.Applications) {
            foreach ($virtual in $app.VirtualDirectories) {
                $physical = [Environment]::ExpandEnvironmentVariables($virtual.PhysicalPath)
                if (-not [IO.Path]::IsPathRooted($physical) -or $physical.Contains('%')) {
                    throw 'An existing IIS virtual directory has an unresolved path.'
                }
                if (Overlaps $root ([IO.Path]::GetFullPath($physical))) {
                    throw 'The new laboratory root overlaps an existing IIS virtual directory.'
                }
            }
        }
        foreach ($binding in $existing.Bindings) {
            if ($binding.Protocol -in @('http','https')) {
                if ($binding.BindingInformation -notmatch ':(\d+):[^:]*$') {
                    throw 'An existing IIS HTTP binding could not be interpreted.'
                }
                $ports[[int]$Matches[1]] = $true
            }
        }
    }

    foreach ($site in $sites) {
        $name = [string]$site.Name
        $pool = [string]$site.Pool
        $port = [int]$site.Port
        $path = [IO.Path]::GetFullPath([string]$site.Path)
        if ($name -notmatch '^AppPublisher-Lab-[a-z0-9-]+$' -or $pool -cne $name -or
            $names.ContainsKey($name) -or $manager.Sites[$name] -or $manager.ApplicationPools[$pool]) {
            throw "IIS site or application pool name conflict: $name"
        }
        if ($port -lt 1024 -or $port -gt 65535 -or $ports.ContainsKey($port) -or $listeners -contains $port -or ($protocol -eq 'https' -and $sslPorts.ContainsKey($port))) {
            throw "HTTP port unavailable: $port"
        }
        if ([IO.Directory]::GetParent($path).FullName -ne $root -or
            [IO.Path]::GetFileName($path) -notmatch '^app-[a-z0-9-]+$') {
            throw 'Invalid laboratory application directory.'
        }
        $names[$name] = $true
        $ports[$port] = $true
    }

    # No changes have been made before this point.
    $stage = 'create new directories and IIS configuration'
    if (Test-Path -LiteralPath $root) { throw 'The laboratory root appeared after preflight.' }
    New-Item -ItemType Directory -Path $root -ErrorAction Stop | Out-Null
    foreach ($site in $sites) {
        if (Test-Path -LiteralPath ([string]$site.Path)) { throw 'An application directory appeared after preflight.' }
        New-Item -ItemType Directory -Path ([string]$site.Path) -ErrorAction Stop | Out-Null
        $pool = $manager.ApplicationPools.Add([string]$site.Pool)
        $pool.ManagedRuntimeVersion = ''
        $pool.ManagedPipelineMode = [Microsoft.Web.Administration.ManagedPipelineMode]::Integrated
        $pool.ProcessModel.IdentityType = [Microsoft.Web.Administration.ProcessModelIdentityType]::ApplicationPoolIdentity
        $pool.AutoStart = $false
        $bindingInformation = ('127.0.0.1:{0}:' -f $site.Port)
        if ($protocol -eq 'https') {
            $web = $manager.Sites.Add([string]$site.Name, $bindingInformation, [string]$site.Path,
                [byte[]]$certificate.GetCertHash(), 'My')
        } else {
            $web = $manager.Sites.Add([string]$site.Name, 'http', $bindingInformation, [string]$site.Path)
        }
        $web.Applications['/'].ApplicationPoolName = [string]$site.Pool
        $web.ServerAutoStart = $false
    }
    $stage = 'commit IIS configuration'
    $manager.CommitChanges()
    $manager.Dispose()
    $manager = $null

    $stage = 'grant application pool read and execute permission'
    foreach ($site in $sites) {
        $path = [string]$site.Path
        $acl = Get-Acl -LiteralPath $path
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            ('IIS AppPool\' + [string]$site.Pool),
            [Security.AccessControl.FileSystemRights]::ReadAndExecute,
            ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),
            [Security.AccessControl.PropagationFlags]::None,
            [Security.AccessControl.AccessControlType]::Allow)
        $acl.SetAccessRule($rule)
        Set-Acl -LiteralPath $path -AclObject $acl
    }

    # Re-read the resulting configuration; never assert success solely from CommitChanges.
    $stage = 'verify created resources'
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    foreach ($site in $sites) {
        $web = $manager.Sites[[string]$site.Name]
        $pool = $manager.ApplicationPools[[string]$site.Pool]
        if ($null -eq $web -or $null -eq $pool -or $web.ServerAutoStart -or $pool.AutoStart -or
            $pool.ManagedRuntimeVersion -ne '' -or $web.Applications['/'].ApplicationPoolName -ne $site.Pool -or
            $web.Applications['/'].VirtualDirectories['/'].PhysicalPath -ne $site.Path -or
            $web.Bindings.Count -ne 1 -or $web.Bindings[0].Protocol -ne $protocol -or
            $web.Bindings[0].BindingInformation -ne ('127.0.0.1:{0}:' -f $site.Port) -or
            @(Get-ChildItem -LiteralPath ([string]$site.Path) -Force).Count -ne 0) {
            throw 'The observed new IIS resources differ from the requested empty laboratory.'
        }
        if ($protocol -eq 'https' -and ($web.Bindings[0].CertificateStoreName -ne 'My' -or
            [int]$web.Bindings[0].SslFlags -ne 0 -or
            [BitConverter]::ToString($web.Bindings[0].CertificateHash).Replace('-','') -ne $thumbprint)) {
            throw 'The observed HTTPS certificate binding differs from the plan.'
        }
    }
    [Console]::Out.WriteLine('LAB_IIS_CREATED')
} catch {
    [Console]::Error.WriteLine(('Stage {0}: {1}' -f $stage, $_.Exception.Message))
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
) { throw 'Invalid certificate reference.' }
        $certificate = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $thumbprint)
        if (-not $certificate.HasPrivateKey) { throw 'HTTPS certificate private key is unavailable.' }
        $protocol = 'https'
        # Include orphan HTTP.sys SSL registrations, not only IIS site bindings.
        # Do not attempt to adopt or replace existing bindings on the planned ports.
        Import-Module WebAdministration -ErrorAction Stop
        $sslPorts = @{}
        foreach ($binding in @(Get-ChildItem IIS:\SslBindings)) {
            $sslPort = 0
            if (-not [int]::TryParse([string]$binding.Port, [ref]$sslPort) -or $sslPort -lt 1 -or $sslPort -gt 65535) {
                throw 'An existing HTTP.sys SSL binding could not be interpreted.'
            }
            $sslPorts[$sslPort] = $true
        }
    }
    if ($sites.Count -eq 0 -or (Test-Path -LiteralPath $root)) {
        throw 'The laboratory root must not exist and the plan must not be empty.'
    }
    $parent = [IO.Directory]::GetParent($root)
    if ($null -eq $parent -or -not $parent.Exists) {
        throw 'The parent of the new laboratory root must already exist.'
    }
    for ($dir = $parent; $null -ne $dir; $dir = $dir.Parent) {
        if (($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Linked or junction ancestors are not allowed.'
        }
    }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -ne [IO.DriveType]::Fixed) {
        throw 'Laboratory storage must be on a local fixed volume.'
    }

    function Overlaps([string]$left, [string]$right) {
        $l = $left.TrimEnd('\') + '\'
        $r = $right.TrimEnd('\') + '\'
        return $l.StartsWith($r, [StringComparison]::OrdinalIgnoreCase) -or $r.StartsWith($l, [StringComparison]::OrdinalIgnoreCase)
    }

    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $redirection = $manager.GetRedirectionConfiguration().GetSection('configurationRedirection')
    if ([bool]$redirection.Attributes['enabled'].Value) {
        throw 'Shared IIS configuration is enabled. Local laboratory provisioning is not allowed.'
    }
    $names = @{}
    $ports = @{}
    $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port })
    foreach ($existing in $manager.Sites) {
        foreach ($app in $existing.Applications) {
            foreach ($virtual in $app.VirtualDirectories) {
                $physical = [Environment]::ExpandEnvironmentVariables($virtual.PhysicalPath)
                if (-not [IO.Path]::IsPathRooted($physical) -or $physical.Contains('%')) {
                    throw 'An existing IIS virtual directory has an unresolved path.'
                }
                if (Overlaps $root ([IO.Path]::GetFullPath($physical))) {
                    throw 'The new laboratory root overlaps an existing IIS virtual directory.'
                }
            }
        }
        foreach ($binding in $existing.Bindings) {
            if ($binding.Protocol -in @('http','https')) {
                if ($binding.BindingInformation -notmatch ':(\d+):[^:]*$') {
                    throw 'An existing IIS HTTP binding could not be interpreted.'
                }
                $ports[[int]$Matches[1]] = $true
            }
        }
    }

    foreach ($site in $sites) {
        $name = [string]$site.Name
        $pool = [string]$site.Pool
        $port = [int]$site.Port
        $path = [IO.Path]::GetFullPath([string]$site.Path)
        if ($name -notmatch '^AppPublisher-Lab-[a-z0-9-]+$' -or $pool -cne $name -or
            $names.ContainsKey($name) -or $manager.Sites[$name] -or $manager.ApplicationPools[$pool]) {
            throw "IIS site or application pool name conflict: $name"
        }
        if ($port -lt 1024 -or $port -gt 65535 -or $ports.ContainsKey($port) -or $listeners -contains $port) {
            throw "HTTP port unavailable: $port"
        }
        if ([IO.Directory]::GetParent($path).FullName -ne $root -or
            [IO.Path]::GetFileName($path) -notmatch '^app-[a-z0-9-]+$') {
            throw 'Invalid laboratory application directory.'
        }
        $names[$name] = $true
        $ports[$port] = $true
    }

    # No changes have been made before this point.
    $stage = 'create new directories and IIS configuration'
    if (Test-Path -LiteralPath $root) { throw 'The laboratory root appeared after preflight.' }
    New-Item -ItemType Directory -Path $root -ErrorAction Stop | Out-Null
    foreach ($site in $sites) {
        if (Test-Path -LiteralPath ([string]$site.Path)) { throw 'An application directory appeared after preflight.' }
        New-Item -ItemType Directory -Path ([string]$site.Path) -ErrorAction Stop | Out-Null
        $pool = $manager.ApplicationPools.Add([string]$site.Pool)
        $pool.ManagedRuntimeVersion = ''
        $pool.ManagedPipelineMode = [Microsoft.Web.Administration.ManagedPipelineMode]::Integrated
        $pool.ProcessModel.IdentityType = [Microsoft.Web.Administration.ProcessModelIdentityType]::ApplicationPoolIdentity
        $pool.AutoStart = $false
        $web = $manager.Sites.Add([string]$site.Name, 'http', ('127.0.0.1:{0}:' -f $site.Port), [string]$site.Path)
        $web.Applications['/'].ApplicationPoolName = [string]$site.Pool
        $web.ServerAutoStart = $false
    }
    $stage = 'commit IIS configuration'
    $manager.CommitChanges()
    $manager.Dispose()
    $manager = $null

    $stage = 'grant application pool read and execute permission'
    foreach ($site in $sites) {
        $path = [string]$site.Path
        $acl = Get-Acl -LiteralPath $path
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            ('IIS AppPool\' + [string]$site.Pool),
            [Security.AccessControl.FileSystemRights]::ReadAndExecute,
            ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),
            [Security.AccessControl.PropagationFlags]::None,
            [Security.AccessControl.AccessControlType]::Allow)
        $acl.SetAccessRule($rule)
        Set-Acl -LiteralPath $path -AclObject $acl
    }

    # Re-read the resulting configuration; never assert success solely from CommitChanges.
    $stage = 'verify created resources'
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    foreach ($site in $sites) {
        $web = $manager.Sites[[string]$site.Name]
        $pool = $manager.ApplicationPools[[string]$site.Pool]
        if ($null -eq $web -or $null -eq $pool -or $web.ServerAutoStart -or $pool.AutoStart -or
            $pool.ManagedRuntimeVersion -ne '' -or $web.Applications['/'].ApplicationPoolName -ne $site.Pool -or
            $web.Applications['/'].VirtualDirectories['/'].PhysicalPath -ne $site.Path -or
            $web.Bindings.Count -ne 1 -or $web.Bindings[0].Protocol -ne 'http' -or
            $web.Bindings[0].BindingInformation -ne ('127.0.0.1:{0}:' -f $site.Port) -or
            @(Get-ChildItem -LiteralPath ([string]$site.Path) -Force).Count -ne 0) {
            throw 'The observed new IIS resources differ from the requested empty laboratory.'
        }
    }
    [Console]::Out.WriteLine('LAB_IIS_CREATED')
} catch {
    [Console]::Error.WriteLine(('Stage {0}: {1}' -f $stage, $_.Exception.Message))
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
