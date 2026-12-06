$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$stage = 'preflight'
$manager = $null

function Overlaps([string]$left, [string]$right) {
    $a = [IO.Path]::GetFullPath($left).TrimEnd('\') + '\'
    $b = [IO.Path]::GetFullPath($right).TrimEnd('\') + '\'
    return $a.StartsWith($b, [StringComparison]::OrdinalIgnoreCase) -or
        $b.StartsWith($a, [StringComparison]::OrdinalIgnoreCase)
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'An elevated terminal is required for IIS provisioning.'
    }
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'IIS management tools unavailable.' }
    Add-Type -Path $dll

    $inputPlan = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetFullPath([string]$inputPlan.Root).TrimEnd('\')
    $sites = @($inputPlan.Sites)
    if ($sites.Count -eq 0 -or -not (Test-Path -LiteralPath $root -PathType Container)) {
        throw 'A persistent existing root and nonempty target set are required.'
    }
    for ($directory = [IO.DirectoryInfo]::new($root); $null -ne $directory; $directory = $directory.Parent) {
        if ($directory.Exists -and ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Linked deployment root or ancestor is unsupported.'
        }
    }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -ne [IO.DriveType]::Fixed) {
        throw 'Standalone installation requires a fixed local volume.'
    }

    $thumbprint = [string]$inputPlan.CertificateThumbprint
    $protocol = 'http'
    $certificate = $null
    if (-not [string]::IsNullOrEmpty($thumbprint)) {
        if ($thumbprint -notmatch '^[0-9A-F]{40}$') { throw 'Invalid certificate identity.' }
        $protocol = 'https'
        $certificate = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $thumbprint)
        if (-not $certificate.HasPrivateKey) { throw 'HTTPS private key unavailable.' }
    }

    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $redirection = $manager.GetRedirectionConfiguration().GetSection('configurationRedirection')
    if ([bool]$redirection.Attributes['enabled'].Value) {
        throw 'Shared IIS configuration cannot be modified by standalone publisher.'
    }
    $occupiedPorts = @{}
    $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port })
    $existingPaths = @()
    foreach ($site in $manager.Sites) {
        foreach ($binding in $site.Bindings) {
            if ($binding.Protocol -notin @('http','https')) { continue }
            if ($binding.BindingInformation -notmatch ':(\d+):[^:]*$') {
                throw 'An existing HTTP binding cannot be interpreted safely.'
            }
            $occupiedPorts[[int]$Matches[1]] = $true
        }
        foreach ($application in $site.Applications) {
            foreach ($directory in $application.VirtualDirectories) {
                $path = [Environment]::ExpandEnvironmentVariables([string]$directory.PhysicalPath)
                if ($path -notmatch '^[A-Za-z]:\\' -or $path.Contains('%')) {
                    throw 'An existing IIS physical path is unresolved.'
                }
                $existingPaths += [IO.Path]::GetFullPath($path)
            }
        }
    }

    $names = @{}
    $plannedPorts = @{}
    $plannedPaths = @()
    foreach ($candidate in $sites) {
        $name = [string]$candidate.Name
        $pool = [string]$candidate.Pool
        $path = [IO.Path]::GetFullPath([string]$candidate.Path).TrimEnd('\')
        $port = [int]$candidate.Port
        if ($name -cnotmatch '^[a-z0-9-]{1,64}$' -or $pool -cne $name -or
            $names.ContainsKey($name) -or $manager.Sites[$name] -or $manager.ApplicationPools[$pool]) {
            throw 'IIS site or pool name conflicts with existing configuration.'
        }
        if ($port -lt 1024 -or $port -gt 65535 -or $occupiedPorts.ContainsKey($port) -or
            $plannedPorts.ContainsKey($port) -or $listeners -contains $port) {
            throw 'IIS binding port is unavailable.'
        }
        if ([IO.Directory]::GetParent($path).FullName -ne $root -or
            [IO.Path]::GetFileName($path) -cne $name -or (Test-Path -LiteralPath $path)) {
            throw 'Deployment target must be a new child named after its owning repository.'
        }
        foreach ($existing in $existingPaths) {
            if (Overlaps $path $existing) { throw 'Deployment target overlaps an existing IIS path.' }
        }
        foreach ($previous in $plannedPaths) {
            if (Overlaps $path $previous) { throw 'Deployment target overlaps another proposed target.' }
        }
        $names[$name] = $true
        $plannedPorts[$port] = $true
        $plannedPaths += $path
    }

    # All checks precede the first creation effect. Any failure after this
    # boundary requires journal-based operator intervention, never auto-delete.
    $stage = 'provisioning'
    foreach ($candidate in $sites) {
        $name = [string]$candidate.Name
        $path = [string]$candidate.Path
        $port = [int]$candidate.Port
        New-Item -Path $path -ItemType Directory -ErrorAction Stop | Out-Null
        $pool = $manager.ApplicationPools.Add($name)
        $pool.ManagedRuntimeVersion = ''
        $pool.ManagedPipelineMode = [Microsoft.Web.Administration.ManagedPipelineMode]::Integrated
        $pool.ProcessModel.IdentityType = [Microsoft.Web.Administration.ProcessModelIdentityType]::ApplicationPoolIdentity
        $pool.AutoStart = $false
        $binding = ('127.0.0.1:{0}:' -f $port)
        if ($protocol -eq 'https') {
            $site = $manager.Sites.Add($name, $binding, $path, [byte[]]($certificate.GetCertHash()), 'My')
        } else {
            $site = $manager.Sites.Add($name, 'http', $binding, $path)
        }
        $site.Applications['/'].ApplicationPoolName = $name
        $site.ServerAutoStart = $false
    }
    $stage = 'commit IIS'
    $manager.CommitChanges()
    $manager.Dispose()
    $manager = $null

    # IIS APPPOOL identities are virtual accounts. Immediately after IIS
    # CommitChanges, Windows may not yet resolve the newly created pool SID.
    # Resolve each exact pool identity with bounded retries; never grant a
    # broader principal as a fallback. Reuse that verified SID for ACL checks.
    # Direct .NET Framework ACL APIs work in Windows PowerShell 5.1 without
    # importing Security modules.
    $stage = 'ACL identity resolution'
    $poolSids = @{}
    $persistedManager = [Microsoft.Web.Administration.ServerManager]::new()
    try {
        foreach ($candidate in $sites) {
            $name = [string]$candidate.Pool
            $persisted = $persistedManager.ApplicationPools[$name]
            if ($null -eq $persisted -or
                $persisted.ProcessModel.IdentityType -ne
                    [Microsoft.Web.Administration.ProcessModelIdentityType]::ApplicationPoolIdentity) {
                throw 'The committed pool identity does not match the verified installation plan.'
            }
        }
    } finally {
        $persistedManager.Dispose()
    }
    foreach ($candidate in $sites) {
        $name = [string]$candidate.Pool
        $account = [Security.Principal.NTAccount]::new('IIS AppPool\' + $name)
        $sid = $null
        for ($attempt = 0; $attempt -lt 8; $attempt++) {
            try {
                $sid = $account.Translate([Security.Principal.SecurityIdentifier])
                break
            } catch {
                # PowerShell may wrap IdentityNotMappedException in a
                # MethodInvocationException. Any other failure is not transient.
                $cause = $_.Exception
                while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
                if ($cause -isnot [Security.Principal.IdentityNotMappedException]) { throw }
                if ($attempt -eq 7) { throw }
                Start-Sleep -Milliseconds 250
            }
        }
        if ($null -eq $sid -or -not $sid.Value.StartsWith('S-1-5-82-', [StringComparison]::Ordinal)) {
            throw 'Pool account did not resolve to an IIS application pool SID.'
        }
        $poolSids[$name] = $sid
    }

    $stage = 'ACL'
    foreach ($candidate in $sites) {
        $path = [string]$candidate.Path
        $sid = $poolSids[[string]$candidate.Pool]
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            $sid,
            [Security.AccessControl.FileSystemRights]::ReadAndExecute,
            ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
                [Security.AccessControl.InheritanceFlags]::ObjectInherit),
            [Security.AccessControl.PropagationFlags]::None,
            [Security.AccessControl.AccessControlType]::Allow)
        $acl = [IO.Directory]::GetAccessControl($path)
        $acl.SetAccessRule($rule)
        [IO.Directory]::SetAccessControl($path, $acl)
    }

    $stage = 'verify ACL'
    foreach ($candidate in $sites) {
        $path = [string]$candidate.Path
        $sid = $poolSids[[string]$candidate.Pool]
        $acl = [IO.Directory]::GetAccessControl($path)
        $matchingRules = @($acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]) |
            Where-Object {
                $_.IdentityReference.Equals($sid) -and
                $_.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and
                ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::ReadAndExecute) -eq
                    [Security.AccessControl.FileSystemRights]::ReadAndExecute -and
                ($_.InheritanceFlags -band ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
                    [Security.AccessControl.InheritanceFlags]::ObjectInherit)) -eq
                    ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
                    [Security.AccessControl.InheritanceFlags]::ObjectInherit)
            })
        if ($matchingRules.Count -lt 1) {
            throw 'The dedicated IIS application pool read ACL was not persisted.'
        }
    }

    $stage = 'verify IIS'
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    foreach ($candidate in $sites) {
        $name = [string]$candidate.Name
        $site = $manager.Sites[$name]
        $pool = $manager.ApplicationPools[$name]
        $binding = ('127.0.0.1:{0}:' -f [int]$candidate.Port)
        if ($null -eq $site -or $null -eq $pool -or
            $site.ServerAutoStart -or $pool.AutoStart -or
            $site.Applications.Count -ne 1 -or
            $site.Applications['/'].ApplicationPoolName -cne $name -or
            $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -cne [string]$candidate.Path -or
            $site.Bindings.Count -ne 1 -or
            $site.Bindings[0].Protocol -cne $protocol -or
            $site.Bindings[0].BindingInformation -cne $binding -or
            @(Get-ChildItem -LiteralPath ([string]$candidate.Path) -Force).Count -ne 0) {
            throw 'New resources did not match the verified plan.'
        }
    }
    [Console]::Out.WriteLine('STANDALONE_IIS_CREATED')
} catch {
    # A failure could have happened after IIS commit. Preserve actual state.
    [Console]::Error.WriteLine('Standalone IIS provisioning failed at ' + $stage)
    if ($env:GITHUB_ACTIONS -eq 'true' -and
        $env:APP_PUBLISHER_TEST_IIS_EXECUTION -eq 'true') {
        # Only our disposable synthetic fixture captures these details through
        # an injected test sink. Production never forwards raw exceptions.
        [Console]::Error.WriteLine('Synthetic fixture detail: ' + $_.Exception.ToString())
    }
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
