<#
.SYNOPSIS
  Hosts DailyTracker.Api in IIS for one or more subdomains (for example pm.tst.travel and uat.tst.travel).

.DESCRIPTION
  For each subdomain this script:
    1. creates <SitesRoot>\<host> and copies the published app into it (the .env and logs are kept),
    2. creates an app pool of its own (No Managed Code, always running),
    3. creates an IIS site bound to http://<host> and, when a certificate is given, https://<host> (SNI),
    4. gives the app pool read access to the folder and write access to logs\.

  Each site reads its own .env from its own folder, so each subdomain can use its own database and keys.
  Secrets are never written by this script: a missing .env is copied from the template for you to fill in.

  Run in an elevated (Administrator) Windows PowerShell on the production server.

.EXAMPLE
  # 1) On the build machine: publish once
  dotnet publish .\src\DailyTracker.Api -c Release -o .\out\DailyTracker

  # 2) On the server: create or update the sites
  .\deploy\Setup-IisSites.ps1 -Domain tst.travel -Subdomains pm,uat -PackagePath E:\Deploy\DailyTracker `
      -SitesRoot E:\IIS -CertThumbprint 'AB12...EF' -EnvTemplate E:\Deploy\.env.example
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]   $Domain,                 # tst.travel
    [Parameter(Mandatory)] [string[]] $Subdomains,             # pm, uat, client1 ...
    [Parameter(Mandatory)] [string]   $PackagePath,            # folder produced by dotnet publish
    [string] $SitesRoot = 'E:\IIS',                            # each site goes in <SitesRoot>\<sub>.<domain>
    [string] $CertThumbprint,                                  # wildcard *.<domain> cert in LocalMachine\My; omit for http only
    [string] $EnvTemplate,                                     # copied to a site's .env when it has none
    [switch] $InstallHostingBundle                             # installs the ASP.NET Core 10 Hosting Bundle with winget
)

$ErrorActionPreference = 'Stop'

# --- Checks -------------------------------------------------------------------------------------------
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in an Administrator PowerShell.'
}
if (-not (Test-Path (Join-Path $PackagePath 'DailyTracker.Api.dll'))) {
    throw "No DailyTracker.Api.dll in '$PackagePath'. Run dotnet publish first."
}

if ($InstallHostingBundle) {
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget install --id Microsoft.DotNet.HostingBundle.10 --exact --silent --accept-package-agreements --accept-source-agreements
    } else {
        # Windows Server usually has no winget: download the installer from Microsoft directly.
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $url = 'https://download.microsoft.com/download/c12714a7-9014-4889-ae73-04ded822c709/cd1bac00-c640-46ef-870d-75b5e60d702e/dotnet-hosting-10.0.14-win.exe'
        $exe = Join-Path $env:TEMP 'dotnet-hosting-10.0.14-win.exe'
        Invoke-WebRequest $url -OutFile $exe -UseBasicParsing
        $p = Start-Process $exe -ArgumentList '/install', '/quiet', '/norestart' -Wait -PassThru
        if ($p.ExitCode -notin 0, 3010) { throw "Hosting Bundle install failed (exit $($p.ExitCode))." }
    }
    iisreset | Out-Null
}
if (-not (Test-Path 'C:\Program Files\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll')) {
    throw 'ASP.NET Core Module is missing (IIS will show 500.19). Re-run with -InstallHostingBundle.'
}

if ($CertThumbprint) {
    $CertThumbprint = ($CertThumbprint -replace '\s', '').ToUpperInvariant()
    if (-not (Test-Path "Cert:\LocalMachine\My\$CertThumbprint")) {
        throw "Certificate $CertThumbprint is not in Cert:\LocalMachine\My."
    }
}

Import-Module WebAdministration

# --- One site per subdomain ---------------------------------------------------------------------------
foreach ($sub in $Subdomains) {
    $hostName = "$sub.$Domain".ToLowerInvariant()
    $siteDir  = Join-Path $SitesRoot $hostName
    $pool     = $hostName
    Write-Host "== $hostName" -ForegroundColor Cyan

    # App pool: .NET Core needs "No Managed Code"; keep it warm so the first visitor does not wait.
    if (-not (Test-Path "IIS:\AppPools\$pool")) { New-WebAppPool -Name $pool | Out-Null }
    Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ''
    Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value 'AlwaysRunning'
    Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)

    # Stop the pool while copying, otherwise the running DLL is locked.
    if ((Get-WebAppPoolState -Name $pool).Value -eq 'Started') { Stop-WebAppPool -Name $pool; Start-Sleep -Seconds 3 }

    # Copy the app. /MIR removes stale files, but the site's .env and logs are left alone.
    New-Item -ItemType Directory -Force -Path $siteDir, (Join-Path $siteDir 'logs') | Out-Null
    robocopy $PackagePath $siteDir /MIR /XF .env /XD logs /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed for $hostName (exit $LASTEXITCODE)." }

    # .env: never overwrite. Create it from the template when missing so the admin can fill it in.
    $envFile = Join-Path $siteDir '.env'
    if (-not (Test-Path $envFile)) {
        if ($EnvTemplate -and (Test-Path $EnvTemplate)) {
            Copy-Item $EnvTemplate $envFile
            Write-Warning "$envFile was created from the template. Fill in every value (own DB and keys) before using the site."
        } else {
            Write-Warning "$envFile is missing. The site will fail with 500.30 until it exists."
        }
    }

    # Permissions: the pool identity reads the app and .env, and writes only to logs.
    $identity = "IIS AppPool\$pool"
    icacls $siteDir /grant "${identity}:(OI)(CI)RX" /T /Q | Out-Null
    icacls (Join-Path $siteDir 'logs') /grant "${identity}:(OI)(CI)M" /T /Q | Out-Null

    # Site and bindings. The host name lets many sites share ports 80 and 443.
    if (-not (Get-Website -Name $hostName)) {
        New-Website -Name $hostName -PhysicalPath $siteDir -ApplicationPool $pool -Port 80 -HostHeader $hostName | Out-Null
    } else {
        Set-ItemProperty "IIS:\Sites\$hostName" -Name physicalPath -Value $siteDir
        Set-ItemProperty "IIS:\Sites\$hostName" -Name applicationPool -Value $pool
    }
    Set-ItemProperty "IIS:\Sites\$hostName" -Name applicationDefaults.preloadEnabled -Value $true

    if ($CertThumbprint) {
        if (-not (Get-WebBinding -Name $hostName -Protocol https -HostHeader $hostName)) {
            New-WebBinding -Name $hostName -Protocol https -Port 443 -HostHeader $hostName -SslFlags 1   # 1 = SNI
        }
        $binding = Get-WebBinding -Name $hostName -Protocol https -HostHeader $hostName
        $binding.AddSslCertificate($CertThumbprint, 'My')
    }

    Start-WebAppPool -Name $pool
    if ((Get-Website -Name $hostName).State -ne 'Started') { Start-Website -Name $hostName }

    # Smoke check with a plain GET to the health endpoint.
    $scheme = if ($CertThumbprint) { 'https' } else { 'http' }
    try {
        $r = Invoke-WebRequest "${scheme}://$hostName/api/health" -UseBasicParsing -TimeoutSec 60
        Write-Host "   ${scheme}://$hostName/api/health -> $($r.StatusCode)" -ForegroundColor Green
    } catch {
        Write-Warning "   ${scheme}://$hostName/api/health failed: $($_.Exception.Message). Check DNS, then $siteDir\logs\stdout_*.log"
    }
}

Write-Host "`nDone. Each subdomain needs a DNS A record pointing to this server." -ForegroundColor Cyan
