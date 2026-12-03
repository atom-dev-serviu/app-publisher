$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$manager = $null
try {
    $request = [Console]::In.ReadToEnd() | ConvertFrom-Json
    Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager = [Microsoft.Web.Administration.ServerManager]::new()
    if ([bool]$manager.GetRedirectionConfiguration().GetSection('configurationRedirection').Attributes['enabled'].Value) {
        throw 'Shared configuration unsupported.'
    }
    $site = $manager.Sites[[string]$request.Site]
    $pool = $manager.ApplicationPools[[string]$request.Pool]
    if ($null -eq $site -or $null -eq $pool) { throw 'Missing target.' }
    $app = $site.Applications[[string]$request.VirtualPath]
    if ($null -eq $app -or $app.ApplicationPoolName -ne $pool.Name -or $app.VirtualDirectories.Count -ne 1) { throw 'Changed target.' }
    $path = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($app.VirtualDirectories['/'].PhysicalPath)).TrimEnd('\')
    if ($path -ne $request.Path) { throw 'Changed destination.' }
    $members = @($manager.Sites | ForEach-Object { $_.Applications } | Where-Object { $_.ApplicationPoolName -eq $pool.Name })
    if ($members.Count -ne 1) { throw 'Shared pool.' }
    # Only explicitly declared per-pool entries. Never export all IIS settings.
    $section = $manager.GetApplicationHostConfiguration().GetSection('system.applicationHost/applicationPools')
    $defaults = $section.GetChildElement('applicationPoolDefaults').GetCollection('environmentVariables')
    $entries = $pool.GetCollection('environmentVariables')
    $ancm = $manager.GetWebConfiguration($site.Name, $app.Path).GetSection('system.webServer/aspNetCore')
    $overrides = $ancm.GetCollection('environmentVariables')
    # The owner declares the complete per-pool configuration for this cut.
    # Refuse additional settings rather than allowing an unobserved alias,
    # command-line/environment selector or connection-name override.
    if ($defaults.Count -ne 0 -or $overrides.Count -ne 0) { throw 'Inherited environment settings unsupported.' }
    foreach ($entry in $entries) {
        if ([string]$entry['name'] -notin @($request.Keys)) { throw 'Undeclared pool setting.' }
    }
    foreach ($key in @('DOTNET_ENVIRONMENT','ASPNETCORE_ENVIRONMENT','DOTNET_ROLL_FORWARD','DOTNET_ROOT','DOTNET_ROOT_X64','ASPNETCORE_URLS','PORT')) {
        if (-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($key,'Machine'))) { throw 'Machine startup override.' }
    }
    $result = [ordered]@{}
    foreach ($key in $request.Keys) {
        $normalized = ([string]$key).Replace('__',':')
        $found = @($entries | Where-Object { ([string]$_['name']).Replace('__',':') -eq $normalized })
        if ($found.Count -gt 1 -or @($defaults | Where-Object { ([string]$_['name']).Replace('__',':') -eq $normalized }).Count -ne 0 -or
            @($overrides | Where-Object { ([string]$_['name']).Replace('__',':') -eq $normalized }).Count -ne 0) { throw 'Ambiguous setting.' }
        if ($found.Count -eq 1 -and [string]$found[0]['name'] -eq [string]$key) { $result[[string]$key] = [string]$found[0]['value'] }
    }
    # Private redirected pipe to Publisher; not an interactive output.
    [Console]::Out.WriteLine((ConvertTo-Json -InputObject $result -Compress -Depth 2))
} catch {
    [Console]::Error.WriteLine('Pool configuration observation failed.')
    exit 1
} finally {
    if ($null -ne $manager) { $manager.Dispose() }
}
