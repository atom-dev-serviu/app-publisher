$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try {
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'IIS management components are unavailable.' }
    Add-Type -Path $dll
    $inputPlan = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetFullPath([string]$inputPlan.Root).TrimEnd('\')
    if (-not (Test-Path -LiteralPath $root -PathType Container)) {
        throw 'The deployment root must already exist.'
    }
    $sdkVersions = @(& dotnet --list-sdks 2>$null)
    $runtimeVersions = @(& dotnet --list-runtimes 2>$null)
    $hasSdk = $sdkVersions.Count -gt 0
    $hasRuntime = @($runtimeVersions | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 10\.' }).Count -gt 0
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    $isElevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $module = Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
    $server = [Microsoft.Web.Administration.ServerManager]::new()
    try {
        # A DLL on disk is insufficient: require ANCM V2 in IIS globalModules.
        $moduleAvailable = $false
        $globalModules = $server.GetApplicationHostConfiguration().GetSection('system.webServer/globalModules').GetCollection()
        $ancmRegistrations = @($globalModules | Where-Object {
            [string]$_.Attributes['name'].Value -eq 'AspNetCoreModuleV2'
        })
        if ($ancmRegistrations.Count -eq 1) {
            $image = [Environment]::ExpandEnvironmentVariables([string]$ancmRegistrations[0].Attributes['image'].Value)
            if ($image -match '^[A-Za-z]:\\' -and -not $image.Contains('%')) {
                $moduleAvailable = (Test-Path -LiteralPath $image -PathType Leaf) -and
                    (Test-Path -LiteralPath $module -PathType Leaf) -and
                    ([IO.Path]::GetFullPath($image) -ieq [IO.Path]::GetFullPath($module))
            }
        }
        $redirection = $server.GetRedirectionConfiguration().GetSection('configurationRedirection')
        $localIis = -not [bool]$redirection.Attributes['enabled'].Value
        $targets = @()
        $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port })
        $allApps = @($server.Sites | ForEach-Object { $_.Applications })
        $ports = @()
        foreach ($otherSite in $server.Sites) {
            foreach ($binding in $otherSite.Bindings) {
                if ($binding.Protocol -notin @('http', 'https')) { continue }
                if ($binding.BindingInformation -match ':(\d+):[^:]*$') { $ports += [int]$Matches[1] }
                else { throw 'An existing IIS binding could not be interpreted safely.' }
            }
        }
        foreach ($request in @($inputPlan.Targets)) {
            $name = [string]$request.SiteName
            $expected = [IO.Path]::GetFullPath([string]$request.Path).TrimEnd('\')
            if ([IO.Directory]::GetParent($expected).FullName -ne $root) {
                throw 'Standalone target must be a direct child of the deployment root.'
            }
            $port = [int]$request.Port
            $scheme = [string]$request.Scheme
            if ($name -notmatch '^[a-z0-9-]{1,64}$' -or $scheme -notin @('http','https') -or
                $port -lt 1024 -or $port -gt 65535) { throw 'Invalid standalone observation target.' }
            $site = $server.Sites[$name]
            $siteExists = $null -ne $site
            $directoryExists = Test-Path -LiteralPath $expected -PathType Container
            $linked = $false
            $ancestor = [IO.DirectoryInfo]::new($expected)
            while ($null -ne $ancestor) {
                if ($ancestor.Exists -and ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                    $linked = $true
                }
                $ancestor = $ancestor.Parent
            }
            $pool = $null
            $physical = $null
            $dedicated = $false
            $bindingMatches = $false
            $noForeign = $false
            $siteAutoStart = $false
            $poolAutoStart = $false
            $siteStarted = $false
            $poolStarted = $false
            $poolConfigurationMatches = $false
            $observedPort = $null
            $observedScheme = $null
            if ($siteExists) {
                $siteAutoStart = [bool]$site.ServerAutoStart
                $siteStarted = $site.State.ToString() -eq 'Started'
                $ownPool = $server.ApplicationPools[$name]
                if ($null -ne $ownPool) {
                    $poolAutoStart = [bool]$ownPool.AutoStart
                    $poolStarted = $ownPool.State.ToString() -eq 'Started'
                    $poolConfigurationMatches = [string]$ownPool.ManagedRuntimeVersion -eq '' -and
                        $ownPool.ManagedPipelineMode.ToString() -eq 'Integrated' -and
                        -not [bool]$ownPool.Enable32BitAppOnWin64 -and
                        $ownPool.ProcessModel.IdentityType.ToString() -eq 'ApplicationPoolIdentity'
                }
                $rootApp = $site.Applications['/']
                if ($null -ne $rootApp) {
                    $pool = [string]$rootApp.ApplicationPoolName
                    $rootVdir = $rootApp.VirtualDirectories['/']
                    if ($null -ne $rootVdir) {
                        $expanded = [Environment]::ExpandEnvironmentVariables([string]$rootVdir.PhysicalPath)
                        if ($expanded -match '^[A-Za-z]:\\' -and -not $expanded.Contains('%')) {
                            $physical = [IO.Path]::GetFullPath($expanded).TrimEnd('\')
                        }
                    }
                    $dedicated = $null -ne $server.ApplicationPools[$name] -and
                        $pool -eq $name -and
                        @($allApps | Where-Object { $_.ApplicationPoolName -eq $name }).Count -eq 1
                    $noForeign = $site.Applications.Count -eq 1 -and $rootApp.VirtualDirectories.Count -eq 1
                }
                if ($site.Bindings.Count -eq 1 -and
                    $site.Bindings[0].BindingInformation -match '^127\\.0\\.0\\.1:(\\d+):
                    $site.Bindings[0].Protocol -eq $scheme -and
                    $site.Bindings[0].BindingInformation -eq ('127.0.0.1:{0}:' -f $port)
                if ($bindingMatches -and $scheme -eq 'https') {
                    $thumbprint = [string]$request.CertificateThumbprint
                    $actual = [BitConverter]::ToString($site.Bindings[0].CertificateHash).Replace('-','')
                    $bindingMatches = $thumbprint -match '^[0-9A-F]{40}$' -and
                        $site.Bindings[0].CertificateStoreName -eq 'My' -and
                        [int]$site.Bindings[0].SslFlags -eq 0 -and $actual -eq $thumbprint
                }
            }
            $manifest = $null
            $manifestError = $null
            if ($directoryExists -and -not $linked) {
                $filename = Join-Path $expected 'publisher.manifest.json'
                if (-not (Test-Path -LiteralPath $filename -PathType Leaf)) {
                    $manifestError = 'Missing installation manifest'
                } else {
                    try {
                        $item = Get-Item -LiteralPath $filename
                        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $item.Length -gt 16384) {
                            throw 'Invalid manifest file'
                        }
                        $data = Get-Content -LiteralPath $filename -Raw -Encoding UTF8 | ConvertFrom-Json
                        if ($data.schemaVersion -ne 1 -or
                            [string]$data.repository -notmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$' -or
                            [string]$data.commit -notmatch '^[a-fA-F0-9]{40}$' -or
                            [string]$data.version -notmatch '^v[0-9]+' -or
                            [string]$data.source.composition -notmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$' -or
                            [string]$data.source.tag -notmatch '^v[0-9]+') {
                            throw 'Invalid manifest contract'
                        }
                        $attempt = [string]$data.attemptId
                        if ($attempt -notmatch '^[a-fA-F0-9]{32}$') {
                            throw 'The installed manifest has no durable attempt identity'
                        }
                        $journalRoot = Join-Path (Join-Path $root '.publisher') 'attempts'
                        $journalPath = Join-Path $journalRoot ('attempt-' + $attempt + '.json')
                        foreach ($check in @((Join-Path $root '.publisher'), $journalRoot, $journalPath)) {
                            if (-not (Test-Path -LiteralPath $check) -or
                                ((Get-Item -LiteralPath $check -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                                throw 'Standalone journal is absent or linked'
                            }
                        }
                        $journalFile = Get-Item -LiteralPath $journalPath -Force
                        if ($journalFile.PSIsContainer -or $journalFile.Length -gt 1048576) {
                            throw 'Invalid journal entry'
                        }
                        $durable = Get-Content -LiteralPath $journalPath -Raw -Encoding UTF8 | ConvertFrom-Json
                        $events = @($durable.events)
                        $matching = @($durable.targets | Where-Object {
                            $_.site -eq $name -and $_.repository -eq [string]$data.repository -and
                            $_.version -eq [string]$data.version -and
                            $_.commit -eq [string]$data.commit -and $_.directory -eq $expected
                        })
                        if ($durable.schemaVersion -ne 1 -or $durable.attempt -ne $attempt -or
                            $durable.root -ne $root -or
                            $durable.composition -ne [string]$data.source.composition -or
                            $durable.tag -ne [string]$data.source.tag -or
                            $events.Count -eq 0 -or $events[-1].phase -cne 'Succeeded' -or
                            $matching.Count -ne 1) {
                            throw 'Installation manifest is not supported by a completed matching journal'
                        }
                        $manifest = [ordered]@{
                            SchemaVersion = 1
                            Repository = [string]$data.repository
                            Version = [string]$data.version
                            Commit = [string]$data.commit
                            Composition = [string]$data.source.composition
                            CompositionTag = [string]$data.source.tag
                            InstallationVerified = $data.installationVerified -eq $true
                            AttemptId = $attempt.ToLowerInvariant()
                        }
                    } catch { $manifestError = 'Invalid installation manifest' }
                }
            }
            $targets += [ordered]@{
                SiteName = $name
                SiteExists = $siteExists
                DirectoryExists = $directoryExists
                IisPhysicalPath = $physical
                IisPool = $pool
                DedicatedPool = $dedicated
                BindingMatches = $bindingMatches
                NoForeignApplications = $noForeign
                Linked = $linked
                PoolNameConflict = $null -ne $server.ApplicationPools[$name] -and -not $siteExists
                PortAvailable = ($ports -notcontains $port) -and ($listeners -notcontains $port)
                InstalledVersion = $manifest
                ManifestError = $manifestError
                SiteAutoStart = $siteAutoStart
                PoolAutoStart = $poolAutoStart
                SiteStarted = $siteStarted
                PoolStarted = $poolStarted
                PoolConfigurationMatches = $poolConfigurationMatches
                ObservedPort = $observedPort
                ObservedScheme = $observedScheme
            }
        }
        [ordered]@{
            Targets = @($targets)
            IisAvailable = $localIis
            DotnetSdkAvailable = $hasSdk
            HostingRuntimeAvailable = $hasRuntime
            IsElevated = $isElevated
            AspNetCoreModuleAvailable = $moduleAvailable
        } | ConvertTo-Json -Depth 6 -Compress
    } finally { $server.Dispose() }
} catch {
    # Never forward arbitrary IIS or manifest content into diagnostic output.
    [Console]::Error.WriteLine('Standalone IIS observation failed.')
    exit 1
}
 -and
                    $site.Bindings[0].Protocol -in @('http','https')) {
                    $observedPort = [int]$Matches[1]
                    $observedScheme = [string]$site.Bindings[0].Protocol
                }
                $bindingMatches = $site.Bindings.Count -eq 1 -and
                    $site.Bindings[0].Protocol -eq $scheme -and
                    $site.Bindings[0].BindingInformation -eq ('127.0.0.1:{0}:' -f $port)
                if ($bindingMatches -and $scheme -eq 'https') {
                    $thumbprint = [string]$request.CertificateThumbprint
                    $actual = [BitConverter]::ToString($site.Bindings[0].CertificateHash).Replace('-','')
                    $bindingMatches = $thumbprint -match '^[0-9A-F]{40}$' -and
                        $site.Bindings[0].CertificateStoreName -eq 'My' -and
                        [int]$site.Bindings[0].SslFlags -eq 0 -and $actual -eq $thumbprint
                }
            }
            $manifest = $null
            $manifestError = $null
            if ($directoryExists -and -not $linked) {
                $filename = Join-Path $expected 'publisher.manifest.json'
                if (-not (Test-Path -LiteralPath $filename -PathType Leaf)) {
                    $manifestError = 'Missing installation manifest'
                } else {
                    try {
                        $item = Get-Item -LiteralPath $filename
                        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $item.Length -gt 16384) {
                            throw 'Invalid manifest file'
                        }
                        $data = Get-Content -LiteralPath $filename -Raw -Encoding UTF8 | ConvertFrom-Json
                        if ($data.schemaVersion -ne 1 -or
                            [string]$data.repository -notmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$' -or
                            [string]$data.commit -notmatch '^[a-fA-F0-9]{40}$' -or
                            [string]$data.version -notmatch '^v[0-9]+' -or
                            [string]$data.source.composition -notmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$' -or
                            [string]$data.source.tag -notmatch '^v[0-9]+') {
                            throw 'Invalid manifest contract'
                        }
                        $attempt = [string]$data.attemptId
                        if ($attempt -notmatch '^[a-fA-F0-9]{32}$') {
                            throw 'The installed manifest has no durable attempt identity'
                        }
                        $journalRoot = Join-Path (Join-Path $root '.publisher') 'attempts'
                        $journalPath = Join-Path $journalRoot ('attempt-' + $attempt + '.json')
                        foreach ($check in @((Join-Path $root '.publisher'), $journalRoot, $journalPath)) {
                            if (-not (Test-Path -LiteralPath $check) -or
                                ((Get-Item -LiteralPath $check -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                                throw 'Standalone journal is absent or linked'
                            }
                        }
                        $journalFile = Get-Item -LiteralPath $journalPath -Force
                        if ($journalFile.PSIsContainer -or $journalFile.Length -gt 1048576) {
                            throw 'Invalid journal entry'
                        }
                        $durable = Get-Content -LiteralPath $journalPath -Raw -Encoding UTF8 | ConvertFrom-Json
                        $events = @($durable.events)
                        $matching = @($durable.targets | Where-Object {
                            $_.site -eq $name -and $_.repository -eq [string]$data.repository -and
                            $_.version -eq [string]$data.version -and
                            $_.commit -eq [string]$data.commit -and $_.directory -eq $expected
                        })
                        if ($durable.schemaVersion -ne 1 -or $durable.attempt -ne $attempt -or
                            $durable.root -ne $root -or
                            $durable.composition -ne [string]$data.source.composition -or
                            $durable.tag -ne [string]$data.source.tag -or
                            $events.Count -eq 0 -or $events[-1].phase -cne 'Succeeded' -or
                            $matching.Count -ne 1) {
                            throw 'Installation manifest is not supported by a completed matching journal'
                        }
                        $manifest = [ordered]@{
                            SchemaVersion = 1
                            Repository = [string]$data.repository
                            Version = [string]$data.version
                            Commit = [string]$data.commit
                            Composition = [string]$data.source.composition
                            CompositionTag = [string]$data.source.tag
                            InstallationVerified = $data.installationVerified -eq $true
                            AttemptId = $attempt.ToLowerInvariant()
                        }
                    } catch { $manifestError = 'Invalid installation manifest' }
                }
            }
            $targets += [ordered]@{
                SiteName = $name
                SiteExists = $siteExists
                DirectoryExists = $directoryExists
                IisPhysicalPath = $physical
                IisPool = $pool
                DedicatedPool = $dedicated
                BindingMatches = $bindingMatches
                NoForeignApplications = $noForeign
                Linked = $linked
                PoolNameConflict = $null -ne $server.ApplicationPools[$name] -and -not $siteExists
                PortAvailable = ($ports -notcontains $port) -and ($listeners -notcontains $port)
                InstalledVersion = $manifest
                ManifestError = $manifestError
                SiteAutoStart = $siteAutoStart
                PoolAutoStart = $poolAutoStart
                SiteStarted = $siteStarted
                PoolStarted = $poolStarted
                PoolConfigurationMatches = $poolConfigurationMatches
            }
        }
        [ordered]@{
            Targets = @($targets)
            IisAvailable = $localIis
            DotnetSdkAvailable = $hasSdk
            HostingRuntimeAvailable = $hasRuntime
            IsElevated = $isElevated
            AspNetCoreModuleAvailable = $moduleAvailable
        } | ConvertTo-Json -Depth 6 -Compress
    } finally { $server.Dispose() }
} catch {
    # Never forward arbitrary IIS or manifest content into diagnostic output.
    [Console]::Error.WriteLine('Standalone IIS observation failed.')
    exit 1
}
