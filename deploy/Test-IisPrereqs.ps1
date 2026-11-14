<#
.SYNOPSIS
  Checks that a server has everything needed to host DailyTracker.Api in IIS from a given folder,
  and reports each item as OK, MISSING or WARN. Changes nothing.

.EXAMPLE
  .\Test-IisPrereqs.ps1 -SitePath E:\IIS\pm.tst.travel
#>
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $SitePath)

$ErrorActionPreference = 'Continue'
$script:problems = 0
function Ok($m)      { Write-Host "[OK]      $m" -ForegroundColor Green }
function Missing($m) { Write-Host "[MISSING] $m" -ForegroundColor Red; $script:problems++ }
function Warn($m)    { Write-Host "[WARN]    $m" -ForegroundColor Yellow }
function Section($m) { Write-Host "`n== $m" -ForegroundColor Cyan }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Warn 'Not running as Administrator: IIS site and app pool checks will be skipped.' }

# --- 1. IIS itself -------------------------------------------------------------------------------------
Section 'IIS'
$w3svc = Get-Service W3SVC -ErrorAction SilentlyContinue
if ($w3svc) { Ok "IIS (W3SVC) installed, status $($w3svc.Status)" } else { Missing 'IIS is not installed (W3SVC service not found).' }
if (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue) {
    # Windows Server
    foreach ($f in 'Web-Server', 'Web-Static-Content', 'Web-Default-Doc', 'Web-Http-Errors', 'Web-Http-Logging', 'Web-Filtering', 'Web-Mgmt-Console') {
        $feat = Get-WindowsFeature $f
        if ($feat.Installed) { Ok "Feature $f" } else { Missing "Feature $f  ->  Install-WindowsFeature $f" }
    }
}

# --- 2. ASP.NET Core Module and runtime ----------------------------------------------------------------
Section 'ASP.NET Core hosting'
$ancm   = 'C:\Program Files\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
$schema = "$env:windir\System32\inetsrv\config\schema\aspnetcore_schema_v2.xml"
if (Test-Path $ancm)   { Ok 'ASP.NET Core Module V2 (aspnetcorev2.dll)' } else { Missing 'ASP.NET Core Module V2  ->  install the .NET 10 Hosting Bundle (500.19 without it)' }
if (Test-Path $schema) { Ok 'aspNetCore config schema' }                 else { Missing 'aspnetcore_schema_v2.xml  ->  install or repair the .NET 10 Hosting Bundle' }
if ($isAdmin) {
    Import-Module WebAdministration -ErrorAction SilentlyContinue
    if (Get-WebGlobalModule -Name AspNetCoreModuleV2 -ErrorAction SilentlyContinue) { Ok 'AspNetCoreModuleV2 registered in IIS' }
    else { Missing 'AspNetCoreModuleV2 not registered in IIS  ->  repair the Hosting Bundle, then iisreset (IIS may have been installed after the bundle)' }
}

# Which ASP.NET Core version does the app need?
$need = $null
$rc = Join-Path $SitePath 'DailyTracker.Api.runtimeconfig.json'
if (Test-Path $rc) {
    $cfg = Get-Content $rc -Raw | ConvertFrom-Json
    $fws = @($cfg.runtimeOptions.framework) + @($cfg.runtimeOptions.frameworks) | Where-Object { $_ }
    $asp = $fws | Where-Object { $_.name -eq 'Microsoft.AspNetCore.App' } | Select-Object -First 1
    if ($asp) { $need = [version]$asp.version; Ok "App targets Microsoft.AspNetCore.App $need" }
} else { Missing "DailyTracker.Api.runtimeconfig.json not in $SitePath (is the app published there?)" }

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (Test-Path $dotnet) {
    $runtimes = & $dotnet --list-runtimes 2>$null | Where-Object { $_ -like 'Microsoft.AspNetCore.App *' }
    $have = $runtimes | ForEach-Object { [version](($_ -split ' ')[1] -replace '-.*$', '') }
    if ($need) {
        $match = $have | Where-Object { $_.Major -eq $need.Major -and $_ -ge $need }
        if ($match) { Ok "ASP.NET Core runtime $($match | Sort-Object | Select-Object -Last 1) installed" }
        else { Missing "ASP.NET Core runtime $($need.Major).x (>= $need) not installed. Installed: $(($have | Sort-Object) -join ', ')" }
    }
} else { Missing '64-bit dotnet not found at C:\Program Files\dotnet  ->  install the .NET 10 Hosting Bundle' }

# --- 3. The site folder --------------------------------------------------------------------------------
Section "Site folder $SitePath"
if (Test-Path $SitePath) { Ok 'Folder exists' } else { Missing 'Folder does not exist'; return }
if (Test-Path (Join-Path $SitePath 'DailyTracker.Api.dll')) { Ok 'DailyTracker.Api.dll present' } else { Missing 'DailyTracker.Api.dll not found' }
if (Test-Path (Join-Path $SitePath 'wwwroot\index.html'))   { Ok 'wwwroot\index.html present' }  else { Missing 'wwwroot\index.html not found (incomplete publish?)' }
if (Get-ChildItem $SitePath -Filter 'xunit*.dll' -ErrorAction SilentlyContinue) { Warn 'Test files (xunit*.dll) found: publish the API project only, not the solution.' }

$wc = Join-Path $SitePath 'web.config'
if (-not (Test-Path $wc)) { Missing 'web.config not found' } else {
    try {
        [xml]$x = Get-Content $wc -Raw
        Ok 'web.config is valid XML'
        $sws = $x.SelectNodes('//system.webServer')
        if ($x.SelectSingleNode('//aspNetCore')) {
            $an = $x.SelectSingleNode('//aspNetCore')
            Ok "aspNetCore: processPath=$($an.processPath) arguments=$($an.arguments) hostingModel=$($an.hostingModel)"
        } else { Missing 'web.config has no <aspNetCore> element' }
        if ($x.SelectSingleNode('//rewrite')) {
            if (Test-Path "$env:windir\System32\inetsrv\rewrite.dll") { Ok 'URL Rewrite installed (web.config uses <rewrite>)' }
            else { Missing 'web.config uses <rewrite> but URL Rewrite is not installed (500.19). Remove the rule or install URL Rewrite 2.1' }
        }
        if ($sws.Count -gt 1) { Warn 'web.config has more than one <system.webServer> section' }
    } catch { Missing "web.config is not valid XML (500.19 / 0x8007000d): $($_.Exception.Message)" }
}

# .env: same search as the app (this folder, then each parent).
$envFile = $null
for ($d = Get-Item $SitePath; $d; $d = $d.Parent) {
    $c = Join-Path $d.FullName '.env'
    if (Test-Path $c) { $envFile = $c; break }
}
if (-not $envFile) { Missing '.env not found in the site folder or any parent (startup fails with 500.30)' } else {
    Ok ".env found: $envFile"
    $vars = @{}
    Get-Content $envFile | Where-Object { $_ -match '^\s*([A-Z0-9_]+)\s*=\s*(.*)$' } | ForEach-Object {
        $vars[$Matches[1]] = $Matches[2].Trim().Trim('"')
    }
    foreach ($k in 'DT_DB_HOST', 'DT_DB_NAME', 'DT_DB_USER', 'DT_DB_PASSWORD', 'DT_DATA_KEY', 'DT_JWT_KEY', 'DT_ADMIN_PASSWORD') {
        if ($vars[$k]) { Ok "$k is set" } else { Missing "$k is empty or missing in .env" }
    }
    if ($vars['DT_JWT_KEY'] -and $vars['DT_JWT_KEY'].Length -lt 32) { Missing 'DT_JWT_KEY is shorter than 32 characters' }
    $tz = if ($vars['DT_TIMEZONE']) { $vars['DT_TIMEZONE'] } else { 'Asia/Kolkata' }
    try { [TimeZoneInfo]::FindSystemTimeZoneById($tz) | Out-Null; Ok "DT_TIMEZONE '$tz' resolves on this server" } catch { Warn "DT_TIMEZONE '$tz' is not a Windows zone name here. Safest value: India Standard Time" }

    # Database reachable?
    $dbHost = $vars['DT_DB_HOST']; $dbPort = if ($vars['DT_DB_PORT']) { [int]$vars['DT_DB_PORT'] } else { 5432 }
    if ($dbHost) {
        $t = Test-NetConnection -ComputerName $dbHost -Port $dbPort -WarningAction SilentlyContinue
        if ($t.TcpTestSucceeded) { Ok "Database port reachable: ${dbHost}:$dbPort" } else { Missing "Cannot reach database at ${dbHost}:$dbPort (is PostgreSQL running / firewall open?)" }
    }
}

# --- 4. IIS site, app pool, bindings, permissions -------------------------------------------------------
if ($isAdmin) {
    Section 'IIS site'
    $full = (Resolve-Path $SitePath).Path.TrimEnd('\')
    $site = Get-Website | Where-Object { [Environment]::ExpandEnvironmentVariables($_.physicalPath).TrimEnd('\') -ieq $full } | Select-Object -First 1
    if (-not $site) { Missing "No IIS site uses $full as its physical path" }
    else {
        Ok "Site '$($site.Name)' ($($site.State))"
        foreach ($b in $site.Bindings.Collection) {
            Ok "Binding $($b.protocol) $($b.bindingInformation)"
            if ($b.protocol -eq 'https' -and -not $b.certificateHash) { Missing "https binding $($b.bindingInformation) has no certificate" }
        }
        if (-not ($site.Bindings.Collection | Where-Object protocol -eq 'https')) { Warn 'No https binding: the app redirects http to https, so add one with a certificate' }

        $poolName = $site.applicationPool
        $pool = Get-Item "IIS:\AppPools\$poolName"
        if ($pool.managedRuntimeVersion -eq '') { Ok "App pool '$poolName': No Managed Code" } else { Warn "App pool '$poolName' uses .NET CLR $($pool.managedRuntimeVersion); set it to No Managed Code" }
        if ($pool.state -eq 'Started') { Ok "App pool '$poolName' started" } else { Missing "App pool '$poolName' is $($pool.state)" }
        if ($pool.enable32BitAppOnWin64) { Warn "App pool '$poolName' has 32-bit enabled; the 64-bit runtime is expected" }

        # Can the pool identity read the folder and .env, and write logs?
        $who = "IIS AppPool\$poolName"
        $acl = (icacls $SitePath) -join "`n"
        if ($acl -match [regex]::Escape($who) -or $acl -match 'IIS_IUSRS' -or $acl -match 'BUILTIN\\Users') { Ok "Folder readable by $who (directly or via a group)" }
        else { Missing "Folder may not be readable by $who  ->  icacls `"$SitePath`" /grant `"${who}:(OI)(CI)RX`"" }
        $logs = Join-Path $SitePath 'logs'
        if (-not (Test-Path $logs)) { Warn "logs folder missing; stdout logging will not work  ->  New-Item -ItemType Directory `"$logs`"" } elseif (-not ((icacls $logs) | Where-Object { $_ -like "*$who*" -and $_ -match '\((M|F)\)' })) {
            Warn "Check $who can write to logs  ->  icacls `"$logs`" /grant `"${who}:(OI)(CI)M`""
        } else { Ok "$who can write to logs" }
    }
}

# --- 5. Latest startup log -----------------------------------------------------------------------------
Section 'Latest stdout log'
$log = Get-ChildItem (Join-Path $SitePath 'logs') -Filter 'stdout*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($log) {
    Write-Host "$($log.FullName)  ($($log.LastWriteTime))"
    $tail = Get-Content $log.FullName -Tail 15
    if ($tail) { $tail | ForEach-Object { Write-Host "   $_" } } else { Write-Host '   (empty: the app started without writing errors)' }
} else { Write-Host 'No stdout log yet (the app has not started from IIS, or logging is off).' }

Write-Host ''
if ($script:problems -eq 0) { Write-Host 'No missing items found.' -ForegroundColor Green } else { Write-Host "$script:problems item(s) missing. Fix those marked [MISSING] first." -ForegroundColor Red }
