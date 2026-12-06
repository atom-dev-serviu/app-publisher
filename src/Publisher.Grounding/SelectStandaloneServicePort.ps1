$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$manager = $null
try {
    $inputPlan = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $root = [IO.Path]::GetFullPath([string]$inputPlan.Root).TrimEnd('\')
    $name = [string]$inputPlan.Name
    $firstPort = [int]$inputPlan.FirstPort
    if ($name -cnotmatch '^[a-z0-9-]{1,64}$' -or $firstPort -lt 1024 -or $firstPort -gt 65535 -or
        -not (Test-Path -LiteralPath $root -PathType Container)) {
        throw 'Invalid standalone service root, name or port.'
    }
    for ($directory = [IO.DirectoryInfo]::new($root); $null -ne $directory; $directory = $directory.Parent) {
        if ($directory.Exists -and ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Linked standalone service deployment root.'
        }
    }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -ne [IO.DriveType]::Fixed) {
        throw 'Standalone service root must belong to a fixed local drive.'
    }
    $destination = Join-Path $root $name
    if (Test-Path -LiteralPath $destination) { throw 'Standalone service destination already exists.' }
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'IIS management tools unavailable.' }
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'An elevated Windows terminal is required.'
    }
    $sdk = @(& dotnet --list-sdks 2>$null)
    $runtimes = @(& dotnet --list-runtimes 2>$null)
    if ($sdk.Count -eq 0 -or @($runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 10\.' }).Count -eq 0) {
        throw '.NET SDK or ASP.NET Core 10 runtime unavailable.'
    }
    Add-Type -Path $dll
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    $module = Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
    $globalModules = $manager.GetApplicationHostConfiguration().GetSection('system.webServer/globalModules').GetCollection()
    $registrations = @($globalModules | Where-Object {
        [string]$_.Attributes['name'].Value -eq 'AspNetCoreModuleV2'
    })
    if ($registrations.Count -ne 1 -or -not (Test-Path -LiteralPath $module -PathType Leaf)) {
        throw 'ASP.NET Core IIS Hosting Bundle is not registered.'
    }
    $registeredImage = [Environment]::ExpandEnvironmentVariables(
        [string]$registrations[0].Attributes['image'].Value)
    if ($registeredImage -notmatch '^[A-Za-z]:\\' -or $registeredImage.Contains('%') -or
        [IO.Path]::GetFullPath($registeredImage) -ine [IO.Path]::GetFullPath($module) -or
        -not (Test-Path -LiteralPath $registeredImage -PathType Leaf)) {
        throw 'Registered AspNetCoreModuleV2 does not match the installed hosting module.'
    }
    if ([bool]$manager.GetRedirectionConfiguration().GetSection('configurationRedirection').Attributes['enabled'].Value) {
        throw 'Shared IIS configuration is unsupported.'
    }
    if ($manager.Sites[$name] -or $manager.ApplicationPools[$name]) {
        throw 'Standalone service site or application pool is already occupied.'
    }
    $occupied = @{}
    foreach ($site in $manager.Sites) {
        foreach ($binding in $site.Bindings) {
            if ($binding.Protocol -in @('http', 'https')) {
                if ($binding.BindingInformation -notmatch ':(\d+):[^:]*$') { throw 'Unrecognized existing HTTP binding.' }
                $occupied[[int]$Matches[1]] = $true
            }
        }
        foreach ($app in $site.Applications) {
            foreach ($virtual in $app.VirtualDirectories) {
                $existing = [Environment]::ExpandEnvironmentVariables([string]$virtual.PhysicalPath)
                if ($existing -notmatch '^[A-Za-z]:\\' -or $existing.Contains('%')) {
                    throw 'An IIS directory path is not resolvable.'
                }
                $existing = [IO.Path]::GetFullPath($existing).TrimEnd('\')
                if ($existing.Equals($destination, [StringComparison]::OrdinalIgnoreCase) -or
                    $existing.StartsWith($destination + '\', [StringComparison]::OrdinalIgnoreCase) -or
                    $destination.StartsWith($existing + '\', [StringComparison]::OrdinalIgnoreCase)) {
                    throw 'Target directory overlaps an IIS-owned path.'
                }
            }
        }
    }
    $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
        ForEach-Object { $_.Port })
    $chosen = $null
    for ($p = $firstPort; $p -le 65535; $p++) {
        if (-not $occupied.ContainsKey($p) -and $listeners -notcontains $p) {
            $chosen = $p
            break
        }
    }
    if ($null -eq $chosen) { throw 'No available HTTP loopback port.' }
    [Console]::Out.WriteLine([string]$chosen)
} catch {
    [Console]::Error.WriteLine('Standalone service init inspection failed (no IIS changes).')
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}