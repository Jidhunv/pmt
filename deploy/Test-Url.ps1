<#
.SYNOPSIS
  Finds out why a site URL is failing (default: pm.tst.travel). Walks the request path step by step:
  DNS -> ports -> certificate -> HTTP/HTTPS response -> (on the server) IIS site, app pool, app logs.
  Changes nothing. Run on the web server as Administrator for the IIS checks; anywhere else for the outside checks.

.EXAMPLE
  .\Test-Url.ps1
  .\Test-Url.ps1 -HostName pm.tst.travel
#>
param([string] $HostName = 'pm.tst.travel')

# Works when pasted too (the param block is skipped in a console paste).
if ([string]::IsNullOrWhiteSpace($HostName)) { $HostName = 'pm.tst.travel' }
$HostName = ($HostName -replace '^https?://', '').TrimEnd('/')

$ErrorActionPreference = 'Continue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor [Net.SecurityProtocolType]::Tls11
$script:issues = New-Object System.Collections.Generic.List[string]
function Ok($m)   { Write-Host "[OK]    $m" -ForegroundColor Green }
function Bad($m, $fix) { Write-Host "[FAIL]  $m" -ForegroundColor Red; if ($fix) { Write-Host "        fix: $fix" -ForegroundColor Yellow }; $script:issues.Add($m) }
function Warn($m) { Write-Host "[WARN]  $m" -ForegroundColor Yellow }
function Info($m) { Write-Host "        $m" -ForegroundColor Gray }
function Section($m) { Write-Host "`n== $m" -ForegroundColor Cyan }

# One HTTP request without following redirects; returns status, headers and the start of the body, even on errors.
function Get-Http([string] $url, [string] $ip = $null) {
    $target = $url
    if ($ip) { $u = [Uri]$url; $target = "$($u.Scheme)://$($ip)$($u.PathAndQuery)" }
    $req = [Net.HttpWebRequest]::Create($target)
    $req.AllowAutoRedirect = $false
    $req.Timeout = 20000
    $req.UserAgent = 'site-check'
    if ($ip) { $req.Host = $HostName }
    $old = [Net.ServicePointManager]::ServerCertificateValidationCallback
    [Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }   # certificate is checked separately
    try { $resp = $req.GetResponse() } catch [Net.WebException] { $resp = $_.Exception.Response; if (-not $resp) { [Net.ServicePointManager]::ServerCertificateValidationCallback = $old; return [pscustomobject]@{ Status = 0; Error = $_.Exception.Message } } } finally { [Net.ServicePointManager]::ServerCertificateValidationCallback = $old }
    $body = ''
    try { $sr = New-Object IO.StreamReader($resp.GetResponseStream()); $body = $sr.ReadToEnd(); $sr.Close() } catch {}
    $r = [pscustomobject]@{
        Status = [int]$resp.StatusCode; Location = $resp.Headers['Location']; Server = $resp.Headers['Server']
        Body = $body; Title = ([regex]::Match($body, '<title>\s*(.*?)\s*</title>', 'IgnoreCase,Singleline')).Groups[1].Value; Error = $null
    }
    $resp.Close()
    return $r
}

# Explains an IIS / ASP.NET Core error page.
function Explain($r) {
    $t = "$($r.Title) $($r.Body)"
    if ($t -match '500\.19')       { return 'IIS cannot read web.config: invalid XML, or the ASP.NET Core Hosting Bundle / URL Rewrite module is missing. Run Test-IisPrereqs.ps1.' }
    if ($t -match '500\.30')       { return 'The app crashed at startup. On the server: cd <site folder>; dotnet .\DailyTracker.Api.dll --check-config' }
    if ($t -match '500\.31|500\.32|500\.33|500\.34|500\.35') { return 'ASP.NET Core runtime or hosting mismatch: install the .NET 10 Hosting Bundle, app pool "No Managed Code", 64-bit.' }
    if ($t -match '502\.5')        { return 'Out-of-process start failure: check processPath/arguments in web.config and the stdout log.' }
    if ($r.Status -eq 503)         { return 'App pool is stopped (often it crashed repeatedly and IIS disabled it). Start it in IIS Manager, then fix the cause from the logs.' }
    if ($r.Status -eq 404 -and $t -match 'IIS') { return 'IIS answered but not with your app: the request went to another site (e.g. Default Web Site) or the site has no host-name binding for this name.' }
    if ($r.Status -eq 404)         { return 'The app answered 404: wwwroot is missing or incomplete in the site folder.' }
    if ($r.Status -eq 403)         { return 'Forbidden: the site folder has no default document / app (web.config missing) or permissions block it.' }
    if ($r.Status -eq 401)         { return 'Windows/Basic authentication is on for the site; the app needs Anonymous authentication enabled.' }
    return ''
}

Write-Host "Checking https://$HostName  (from $env:COMPUTERNAME, $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))" -ForegroundColor White

# --- 1. DNS -----------------------------------------------------------------------------------------------
Section 'DNS'
$ips = @()
try {
    $ips = @([Net.Dns]::GetHostAddresses($HostName) | Where-Object { $_.AddressFamily -eq 'InterNetwork' } | ForEach-Object { $_.ToString() })
    if ($ips) { Ok "$HostName resolves to $($ips -join ', ')" } else { Bad "$HostName has no IPv4 address" 'Add an A record for the name pointing to the web server.' }
} catch { Bad "$HostName does not resolve: $($_.Exception.Message)" 'Add a DNS A record (or a hosts-file entry for testing) pointing to the web server IP.' }
$hostsLine = Get-Content "$env:windir\System32\drivers\etc\hosts" -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch '^\s*#' -and $_ -match "\s$([regex]::Escape($HostName))(\s|$)" }
if ($hostsLine) { Warn "hosts file overrides DNS on this machine: $($hostsLine.Trim())" }
$localIps = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | ForEach-Object IPAddress) + '127.0.0.1'
$onServer = [bool]($ips | Where-Object { $localIps -contains $_ })
if ($ips -and -not $onServer) { Info "Public address differs from this machine's addresses ($(($localIps | Select-Object -Unique) -join ', ')). Normal behind NAT or a load balancer; the IIS checks below decide by binding." }

# --- 2. Ports ---------------------------------------------------------------------------------------------
Section 'Ports'
$port = @{}
foreach ($p in 80, 443) {
    if (-not $ips) { break }
    $t = Test-NetConnection -ComputerName $ips[0] -Port $p -WarningAction SilentlyContinue
    $port[$p] = $t.TcpTestSucceeded
    if ($t.TcpTestSucceeded) { Ok "Port $p open on $($ips[0])" }
    else { Bad "Port $p closed on $($ips[0])" "Open TCP $p in Windows Firewall / the network firewall, and make sure IIS has a binding on $p (and is running)." }
}

# --- 3. Certificate -----------------------------------------------------------------------------------------
Section 'Certificate (https)'
if ($port[443]) {
    try {
        $tcp = New-Object Net.Sockets.TcpClient($ips[0], 443)
        $script:sslErrors = $null
        $ssl = New-Object Net.Security.SslStream($tcp.GetStream(), $false, { param($s, $c, $ch, $e) $script:sslErrors = $e; $true })
        $ssl.AuthenticateAsClient($HostName)
        $cert = New-Object Security.Cryptography.X509Certificates.X509Certificate2($ssl.RemoteCertificate)
        $ssl.Dispose(); $tcp.Close()
        $names = ($cert.Extensions | Where-Object { $_.Oid.FriendlyName -eq 'Subject Alternative Name' } | ForEach-Object { $_.Format($false) }) -join ', '
        Info "Subject: $($cert.Subject)"; Info "Names:   $names"; Info "Valid:   $($cert.NotBefore.ToString('yyyy-MM-dd')) to $($cert.NotAfter.ToString('yyyy-MM-dd'))"
        if ($cert.NotAfter -lt (Get-Date)) { Bad 'Certificate has EXPIRED' 'Renew the certificate and bind the new one to the https binding.' } elseif ($cert.NotAfter -lt (Get-Date).AddDays(14)) { Warn "Certificate expires in $([int]($cert.NotAfter - (Get-Date)).TotalDays) days" }
        if ("$script:sslErrors" -match 'RemoteCertificateNameMismatch') { Bad "Certificate does not cover $HostName" "Bind a certificate for $HostName or *.$(($HostName -split '\.',2)[1]) to the https binding (with SNI)." }
        if ("$script:sslErrors" -match 'RemoteCertificateChainErrors') { Bad 'Certificate is not trusted (self-signed or missing intermediate)' 'Install the full chain (intermediate CA) on the server, or use a certificate from a public CA.' }
        if ("$script:sslErrors" -eq 'None') { Ok 'Certificate is valid and trusted for this name' }
    } catch { Bad "TLS handshake failed: $($_.Exception.GetBaseException().Message)" 'The https binding has no certificate, or the SNI host name on the binding does not match. Check the https binding in IIS.' }
} else { Info 'Skipped (port 443 closed).' }

# --- 4. HTTP and HTTPS responses --------------------------------------------------------------------------
Section 'Responses'
foreach ($u in "http://$HostName/", "https://$HostName/", "https://$HostName/api/health") {
    if ($u -like 'https*' -and -not $port[443]) { continue }
    if ($u -like 'http:*' -and -not $port[80]) { continue }
    $r = Get-Http $u
    if ($r.Status -eq 0) { Bad "$u -> no response: $($r.Error)" 'See the port and certificate checks above.'; continue }
    $label = "$u -> $($r.Status)" + $(if ($r.Title) { " ($($r.Title))" } else { '' })
    if ($r.Status -in 301, 302, 307, 308) {
        if ($r.Location -like "https://$HostName*") { Ok "$label redirects to $($r.Location)" } else { Warn "$label redirects to $($r.Location)" }
    } elseif ($r.Status -eq 200) {
        if ($u -like '*api/health' -and $r.Body -match '"ok"') { Ok "$label  - the app is running" } elseif ($r.Title -match 'IIS Windows') { Bad "$label is the default IIS page, not the app" "The request reached the Default Web Site. Add a binding with host name $HostName to the app's site, or stop the Default Web Site." }
        else { Ok $label }
    } else {
        Bad $label (Explain $r)
    }
}

# --- 5. On the web server: IIS site, app pool, app ------------------------------------------------------------
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (Get-Service W3SVC -ErrorAction SilentlyContinue) {
    Section 'IIS on this machine'
    if (-not $isAdmin) { Warn 'Not running as Administrator: IIS site checks skipped. Re-run in an Administrator PowerShell.' }
    else {
        Import-Module WebAdministration
        $w3 = Get-Service W3SVC; if ($w3.Status -ne 'Running') { Bad "IIS service (W3SVC) is $($w3.Status)" 'Start-Service W3SVC' } else { Ok 'IIS service running' }

        # Which site answers for this host name? Exact host-name binding first, then a catch-all binding.
        $sites = Get-Website
        $match = foreach ($s in $sites) { foreach ($b in $s.Bindings.Collection) {
            $parts = $b.bindingInformation -split ':'   # ip:port:host
            [pscustomobject]@{ Site = $s; Protocol = $b.protocol; Port = $parts[1]; Host = $parts[2]; Cert = $b.certificateHash; Sni = $b.sslFlags }
        } }
        $exact = @($match | Where-Object { $_.Host -ieq $HostName })
        $catch = @($match | Where-Object { -not $_.Host -and $_.Protocol -like 'http*' })
        if (-not $exact) {
            if (-not $onServer -and -not $catch) { Info "This machine's IIS has no binding for $HostName, so the site is probably served by another server. Run this script there." } else { Bad "No IIS binding has host name $HostName" "New-WebBinding -Name '<site>' -Protocol http -Port 80 -HostHeader '$HostName'   (and https/443 with -SslFlags 1)" }
            if ($catch) { Info "Requests fall through to: $(($catch | ForEach-Object { "$($_.Site.Name) ($($_.Protocol) :$($_.Port))" }) -join ', ')" }
        } else {
            $site = $exact[0].Site
            Ok "Site '$($site.Name)' has bindings: $(($exact | ForEach-Object { "$($_.Protocol)/$($_.Port)" }) -join ', ')"
            if (-not ($exact | Where-Object Protocol -eq 'https')) { Warn 'No https binding for this name (the app redirects http to https)' }
            foreach ($b in $exact | Where-Object Protocol -eq 'https') { if (-not $b.Cert) { Bad 'https binding has no certificate' "Bind a certificate: (Get-WebBinding -Name '$($site.Name)' -Protocol https -HostHeader '$HostName').AddSslCertificate('<thumbprint>','My')" } }
            if ($site.State -ne 'Started') { Bad "Site '$($site.Name)' is $($site.State)" "Start-Website '$($site.Name)'" } else { Ok "Site '$($site.Name)' started" }

            $path = [Environment]::ExpandEnvironmentVariables($site.physicalPath)
            Info "Physical path: $path"
            $poolName = $site.applicationPool
            $pool = Get-Item "IIS:\AppPools\$poolName"
            if ($pool.state -ne 'Started') { Bad "App pool '$poolName' is $($pool.state)" "Start-WebAppPool '$poolName' (if it stops again, the app is crashing: see the logs below)" } else { Ok "App pool '$poolName' started" }
            if ($pool.managedRuntimeVersion) { Warn "App pool uses .NET CLR '$($pool.managedRuntimeVersion)'; set it to No Managed Code" }
            $anon = (Get-WebConfigurationProperty -PSPath 'IIS:\' -Location $site.Name -Filter 'system.webServer/security/authentication/anonymousAuthentication' -Name enabled).Value
            if (-not $anon) { Bad 'Anonymous authentication is disabled for the site' "Enable it: Set-WebConfigurationProperty -PSPath 'IIS:\' -Location '$($site.Name)' -Filter system.webServer/security/authentication/anonymousAuthentication -Name enabled -Value True" }

            foreach ($f in 'web.config', 'DailyTracker.Api.dll', 'wwwroot\index.html') {
                if (Test-Path (Join-Path $path $f)) { Ok "$f present" } else { Bad "$f missing in $path" 'Copy the full published build into the site folder (not a subfolder).' }
            }
            try { [xml](Get-Content (Join-Path $path 'web.config') -Raw) | Out-Null } catch { Bad 'web.config is not valid XML' 'Replace it with the one from the published build.' }

            # Ask IIS directly with the right Host header (skips DNS, firewall and certificate).
            $direct = Get-Http "http://$HostName/api/health" '127.0.0.1'
            if ($direct.Status -in 301, 302, 307, 308) { $direct = Get-Http "https://$HostName/api/health" '127.0.0.1' }
            if ($direct.Status -eq 200 -and $direct.Body -match '"ok"') { Ok 'Local request to the app (Host header, 127.0.0.1) works: any failure is DNS, firewall or certificate' } elseif ($direct.Status) { Bad "Local request to the app -> $($direct.Status) $($direct.Title)" (Explain $direct) }

            Section 'App logs'
            $log = Get-ChildItem (Join-Path $path 'logs') -Filter 'stdout*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($log) {
                Info "$($log.FullName)  ($($log.LastWriteTime))"
                Get-Content $log.FullName -Tail 20 | ForEach-Object { Info "  $_" }
            } else { Info 'No stdout log (logging off, or the logs folder is missing / not writable by the app pool).' }
            Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddHours(-2) } -MaxEvents 200 -ErrorAction SilentlyContinue |
                Where-Object { $_.ProviderName -match 'AspNetCore|\.NET Runtime|WAS' -and $_.LevelDisplayName -in 'Error', 'Warning' } |
                Select-Object -First 3 | ForEach-Object { Info "Event $($_.TimeCreated.ToString('HH:mm:ss')) $($_.ProviderName): $((($_.Message -split "`n") | Select-Object -First 3) -join ' ')" }
        }
    }
}

# --- Summary --------------------------------------------------------------------------------------------------
Write-Host ''
if ($script:issues.Count -eq 0) { Write-Host "No problems found for $HostName." -ForegroundColor Green } else {
    Write-Host "$($script:issues.Count) problem(s):" -ForegroundColor Red
    $script:issues | Select-Object -First 5 | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
}
