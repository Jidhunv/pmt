<#
.SYNOPSIS
  Tests the database connection exactly as DailyTracker.Api will make it, and opens the result as an HTML report.
  Works while the site is down (the app needs the database to start, so it cannot test it for you).
  Never shows the password: only its length and shape.

.EXAMPLE
  Save this file as Test-Db.ps1 on the server (do not paste it into the console), then:
  .\Test-Db.ps1 -SitePath E:\pm.tst.travel
#>
[CmdletBinding()]
param(
    # Not mandatory on purpose: a mandatory prompt swallows the next line when the script is pasted into a console.
    [string] $SitePath = (Get-Location).Path,
    [string] $Report = (Join-Path $env:TEMP 'dailytracker-db-test.html')
)

$ErrorActionPreference = 'Continue'
# When the script is pasted into a console the param block is skipped, so fall back to the current folder here too.
if ([string]::IsNullOrWhiteSpace($SitePath)) { $SitePath = (Get-Location).Path }
if (-not (Test-Path -LiteralPath $SitePath -PathType Container)) {
    Write-Host "Site folder '$SitePath' does not exist. Run:  .\Test-Db.ps1 -SitePath E:\pm.tst.travel" -ForegroundColor Red
    return
}
$SitePath = (Resolve-Path -LiteralPath $SitePath).Path
$rows = New-Object System.Collections.Generic.List[object]
function Add-Row($status, $check, $detail, $fix = '') { $rows.Add([pscustomobject]@{ Status = $status; Check = $check; Detail = $detail; Fix = $fix }) }
function Enc($s) { [System.Net.WebUtility]::HtmlEncode([string]$s) }

# --- 1. Find .env the way the app does (site folder, then each parent) -----------------------------------
$envFile = $null; $searched = @()
for ($d = Get-Item $SitePath -ErrorAction SilentlyContinue; $d; $d = $d.Parent) {
    $c = Join-Path $d.FullName '.env'
    if (Test-Path $c) { $searched += "$c  <- found, used"; $envFile = $c; break }
    $searched += "$c  (not there)"
}
Add-Row 'INFO' '.env search' ($searched -join "`n")
if ($envFile) { Add-Row 'OK' '.env file' "$envFile`n(last changed $((Get-Item -Force -LiteralPath $envFile).LastWriteTime.ToString('yyyy-MM-dd HH:mm')))" } else { Add-Row 'FAIL' '.env file' "Not found in $SitePath or any parent folder" 'Create .env in the site folder (see .env.example).' }

# Any other .env further up would be ignored, but flag it so nobody edits the wrong file.
if ($envFile) {
    for ($d = (Get-Item -Force -LiteralPath $envFile).Directory.Parent; $d; $d = $d.Parent) {
        $c = Join-Path $d.FullName '.env'
        if (Test-Path $c) { Add-Row 'WARN' 'Other .env' "$c exists but is NOT used (the app stops at $envFile)" 'Delete it or keep it in mind so the wrong file is not edited.' }
    }
}

# Parse .env close to how the app's reader does: single quotes are literal, double quotes are trimmed,
# unquoted values stop at " #" (inline comment). The app never overwrites a value it already has, so when a
# name appears twice the FIRST line wins.
$fileVals = @{}; $rawVals = @{}; $seen = @{}
if ($envFile) {
    $lineNo = 0
    foreach ($line in Get-Content $envFile) {
        $lineNo++
        if ($line -notmatch '^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$') { continue }
        $k = $Matches[1]; $v = $Matches[2]
        if ($seen.ContainsKey($k)) { $seen[$k] += $lineNo; continue }
        $seen[$k] = @($lineNo); $rawVals[$k] = $v
        if ($v -match "^'(.*)'\s*$")      { $v = $Matches[1] } elseif ($v -match '^"(.*)"\s*$')  { $v = $Matches[1] }
        else                              { $v = ($v -split '\s#', 2)[0].Trim() }
        $fileVals[$k] = $v
    }
    foreach ($k in $seen.Keys | Where-Object { $_ -like 'DT_*' -and $seen[$_].Count -gt 1 } | Sort-Object) {
        Add-Row 'FAIL' "$k duplicated" "Defined on lines $($seen[$k] -join ', '). The app uses line $($seen[$k][0]) and ignores the rest." "Delete the lines you do not want, keeping one $k."
    }
}

# --- 2. Effective values: a real environment variable wins over .env --------------------------------------
$names = 'DT_DB_HOST', 'DT_DB_PORT', 'DT_DB_NAME', 'DT_DB_USER', 'DT_DB_PASSWORD', 'DT_DB_SSLMODE'
$eff = @{}; $src = @{}
foreach ($n in $names) {
    $machine = [Environment]::GetEnvironmentVariable($n, 'Machine')
    $user    = [Environment]::GetEnvironmentVariable($n, 'User')
    if ($machine) {
        $eff[$n] = $machine; $src[$n] = 'Windows environment variable (Machine), not .env'
        Add-Row 'WARN' "$n source" 'Machine environment variable (overrides .env, used by IIS too)' "Remove it if .env should be used: [Environment]::SetEnvironmentVariable('$n', `$null, 'Machine')"
    } elseif ($user) {
        $eff[$n] = $user; $src[$n] = 'Windows environment variable (User), not .env'
        Add-Row 'WARN' "$n source" 'User environment variable: used when YOU run the app, but NOT by IIS' "Put the value in .env and remove it: [Environment]::SetEnvironmentVariable('$n', `$null, 'User')"
    } elseif ($fileVals.ContainsKey($n)) {
        $eff[$n] = $fileVals[$n]; $src[$n] = "$envFile, line $($seen[$n][0])"
    } else {
        $src[$n] = 'not set (app default used)'
    }
}
if (-not $eff['DT_DB_PORT'])    { $eff['DT_DB_PORT'] = '5432' }
if (-not $eff['DT_DB_SSLMODE']) { $eff['DT_DB_SSLMODE'] = 'Prefer' }

foreach ($n in 'DT_DB_HOST', 'DT_DB_PORT', 'DT_DB_NAME', 'DT_DB_USER', 'DT_DB_SSLMODE') {
    if ($eff[$n]) { Add-Row 'OK' $n "$($eff[$n])`nfrom: $($src[$n])" } else { Add-Row 'FAIL' $n "Empty or missing`nfrom: $($src[$n])" "Set $n in $envFile" }
}

# Password: shape only.
$pw = $eff['DT_DB_PASSWORD']
if (-not $pw) { Add-Row 'FAIL' 'DT_DB_PASSWORD' "Empty or missing`nfrom: $($src['DT_DB_PASSWORD'])" "Set DT_DB_PASSWORD in $envFile" } else {
    $shape = "length $($pw.Length), from: $($src['DT_DB_PASSWORD'])"
    $raw = [string]$rawVals['DT_DB_PASSWORD']
    $notes = @()
    if ($raw -match '\$' -and $raw -notmatch "^\s*'") { $notes += 'contains $ outside single quotes: the app may read it as a variable' }
    if ($raw -match '\s#' -and $raw -notmatch '^\s*["'']') { $notes += 'contains " #" unquoted: the app reads the rest as a comment' }
    if ($raw -match '^\s|\s$') { $notes += 'leading or trailing spaces' }
    if ($notes) { Add-Row 'WARN' 'DT_DB_PASSWORD' "$shape; $($notes -join '; ')" "Wrap the value in single quotes in .env, e.g. DT_DB_PASSWORD='p@ss#1`$x', then set the same password in PostgreSQL." }
    else { Add-Row 'OK' 'DT_DB_PASSWORD' "$shape (value not shown)" }
}

# --- 3. Network and server ---------------------------------------------------------------------------------
$dbHost = $eff['DT_DB_HOST']; $dbPort = [int]$eff['DT_DB_PORT']
if ($dbHost) {
    $t = Test-NetConnection -ComputerName $dbHost -Port $dbPort -WarningAction SilentlyContinue
    if ($t.TcpTestSucceeded) { Add-Row 'OK' 'Port reachable' "${dbHost}:$dbPort" }
    else { Add-Row 'FAIL' 'Port reachable' "Nothing answers on ${dbHost}:$dbPort" 'Start the PostgreSQL service, or fix DT_DB_HOST / DT_DB_PORT / firewall.' }
}
$svc = Get-Service *postgres* -ErrorAction SilentlyContinue
if ($svc) { Add-Row 'OK' 'PostgreSQL services' (($svc | ForEach-Object { "$($_.Name) ($($_.Status))" }) -join ', ') } else { Add-Row 'WARN' 'PostgreSQL services' 'No PostgreSQL service on this machine (fine if the database is on another server)' }

# --- 4. Log in with the app's exact settings --------------------------------------------------------------
$psql = Get-ChildItem 'C:\Program Files\PostgreSQL\*\bin\psql.exe' -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1
if (-not $psql) { Add-Row 'WARN' 'Login test' 'psql.exe not found under C:\Program Files\PostgreSQL, so the login could not be tested' 'Install the PostgreSQL command line tools, or run this on the database server.' } elseif ($dbHost -and $eff['DT_DB_USER'] -and $pw) {
    $env:PGPASSWORD = $pw
    $env:PGCONNECT_TIMEOUT = '5'
    $env:PGSSLMODE = $eff['DT_DB_SSLMODE'].ToLowerInvariant()
    $common = @('-h', $dbHost, '-p', "$dbPort", '-U', $eff['DT_DB_USER'], '-d', $eff['DT_DB_NAME'], '-w', '-X', '-tA', '-v', 'ON_ERROR_STOP=1')
    # SQL goes in through stdin: Windows PowerShell 5.1 strips double quotes from native command arguments.
    function Invoke-Sql($sql) { $r = $sql | & $psql.FullName @common 2>&1; [pscustomobject]@{ Ok = ($LASTEXITCODE -eq 0); Text = ($r | Out-String).Trim() } }

    $login = Invoke-Sql "select current_user || ' on ' || current_database() || ' | ' || split_part(version(), ',', 1);"
    $text = $login.Text
    if ($login.Ok) {
        Add-Row 'OK' 'Login as the app' $text
        # Tell "no tables yet" apart from "tables exist but belong to someone else".
        $owners = Invoke-Sql "select coalesce(string_agg(distinct tableowner, ', '), '') || '|' || count(*) || '|' || count(*) filter (where tableowner <> current_user) from pg_tables where schemaname = 'public';"
        $o = $owners.Text -split '\|'
        $tableCount = [int]$o[1]; $foreign = [int]$o[2]
        if ($tableCount -eq 0) { Add-Row 'OK' 'Schema' 'Empty database: the app creates the tables on its first start' }
        else {
            if ($foreign -gt 0) {
                Add-Row 'FAIL' 'Table owners' "$foreign of $tableCount tables are owned by: $($o[0]) (not $($eff['DT_DB_USER'])). The app gets 'permission denied' (42501)." "Check these are this app's tables (compare the migration list), then as the postgres superuser make $($eff['DT_DB_USER']) the owner, or point DT_DB_NAME at a new empty database."
            }
            $mig = Invoke-Sql "select count(*) || ' migrations applied, latest ' || coalesce(max(""MigrationId""), '-') from ""__EFMigrationsHistory"";"
            if ($mig.Ok) { Add-Row 'OK' 'Schema' $mig.Text }
            elseif ($mig.Text -match 'permission denied|42501') { Add-Row 'FAIL' 'Schema' "$tableCount tables exist, but $($eff['DT_DB_USER']) may not read __EFMigrationsHistory" 'See Table owners above.' }
            elseif ($mig.Text -match 'does not exist') { Add-Row 'WARN' 'Schema' "$tableCount tables exist but none are from this app (no __EFMigrationsHistory). The database may belong to another application." 'Use a separate, empty database for this app (set DT_DB_NAME).' }
            else { Add-Row 'WARN' 'Schema' $mig.Text }
        }
        $tables = Invoke-Sql "select string_agg(table_name, ', ' order by table_name) from information_schema.tables where table_schema = 'public' and lower(table_name) in ('users', 'appusers');"
        if ($tables.Ok -and $tables.Text) {
            $t = ($tables.Text -split ',\s*')[0]
            $users = Invoke-Sql "select count(*) from ""$t"";"
            if ($users.Ok) { Add-Row 'OK' 'Users' "$($users.Text) user account(s)" }
        }
        $priv = Invoke-Sql "select has_database_privilege(current_user, current_database(), 'CREATE')::text;"
        if ($priv.Text -eq 'true') { Add-Row 'OK' 'Permissions' 'The app user can create tables (needed for migrations)' }
        else { Add-Row 'FAIL' 'Permissions' 'The app user cannot create tables in this database' "As the postgres superuser: ALTER DATABASE $($eff['DT_DB_NAME']) OWNER TO $($eff['DT_DB_USER']);" }
    } else {
        $fix = 'Check the message.'
        if ($text -match '28P01|password authentication failed') { $fix = "PostgreSQL rejects this password for user '$($eff['DT_DB_USER'])'. As the postgres superuser run: ALTER ROLE $($eff['DT_DB_USER']) WITH LOGIN PASSWORD '<the DT_DB_PASSWORD value>';  (or CREATE ROLE if it does not exist)" } elseif ($text -match '3D000|does not exist') { $fix = "Create it as the postgres superuser: CREATE DATABASE $($eff['DT_DB_NAME']) OWNER $($eff['DT_DB_USER']);" } elseif ($text -match 'pg_hba') { $fix = 'Add a line to pg_hba.conf allowing this host, e.g.  host all all 127.0.0.1/32 scram-sha-256  then restart PostgreSQL.' } elseif ($text -match 'timeout|could not connect|Connection refused') { $fix = 'PostgreSQL is not reachable: start the service or open the firewall.' } elseif ($text -match 'SSL') { $fix = 'Set DT_DB_SSLMODE=Prefer (or Disable) in .env, or enable SSL on the server.' }
        Add-Row 'FAIL' 'Login as the app' $text $fix
    }
    Remove-Item Env:PGPASSWORD, Env:PGCONNECT_TIMEOUT, Env:PGSSLMODE -ErrorAction SilentlyContinue
}

# --- 5. Write the HTML report -------------------------------------------------------------------------------
$fails = @($rows | Where-Object Status -eq 'FAIL').Count
$warns = @($rows | Where-Object Status -eq 'WARN').Count
$summary = if ($fails) { "$fails problem(s) found" } elseif ($warns) { "Database login works, $warns warning(s)" } else { 'Database login works' }
$summaryClass = if ($fails) { 'fail' } elseif ($warns) { 'warn' } else { 'ok' }

$tr = foreach ($r in $rows) {
    "<tr><td><span class='pill $($r.Status.ToLower())'>$($r.Status)</span></td><td>$(Enc $r.Check)</td><td><code>$(Enc $r.Detail)</code></td><td>$(Enc $r.Fix)</td></tr>"
}

$html = @"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Database Check</title>
<style>
  :root { --bg:#f6f7f9; --card:#fff; --text:#1d2330; --muted:#5b6475; --line:#e3e6eb;
          --ok:#1f7a45; --ok-bg:#e3f4ea; --warn:#8a5a00; --warn-bg:#fdf1d8; --fail:#b42318; --fail-bg:#fde5e3; }
  @media (prefers-color-scheme: dark) {
    :root { --bg:#14171c; --card:#1c2027; --text:#e6e9ee; --muted:#9aa3b2; --line:#2c323c;
            --ok:#5fd394; --ok-bg:#16301f; --warn:#f0c060; --warn-bg:#352a12; --fail:#ff8a80; --fail-bg:#3a1a18; }
  }
  * { box-sizing: border-box; }
  body { margin:0; padding:24px 16px; background:var(--bg); color:var(--text);
         font:14px/1.5 "Segoe UI", system-ui, sans-serif; }
  main { max-width:1100px; margin:0 auto; }
  h1 { font-size:22px; margin:0 0 4px; }
  .meta { color:var(--muted); margin-bottom:16px; }
  .summary { padding:12px 16px; border-radius:8px; font-weight:600; margin-bottom:16px; }
  .summary.ok { background:var(--ok-bg); color:var(--ok); }
  .summary.warn { background:var(--warn-bg); color:var(--warn); }
  .summary.fail { background:var(--fail-bg); color:var(--fail); }
  .card { background:var(--card); border:1px solid var(--line); border-radius:8px; overflow-x:auto; }
  table { width:100%; border-collapse:collapse; }
  th, td { text-align:left; padding:10px 12px; border-bottom:1px solid var(--line); vertical-align:top; }
  th { font-size:12px; text-transform:uppercase; letter-spacing:.04em; color:var(--muted); }
  tr:last-child td { border-bottom:0; }
  code { font-family:Consolas, monospace; font-size:13px; white-space:pre-wrap; word-break:break-word; }
  .pill { display:inline-block; min-width:48px; text-align:center; padding:2px 8px; border-radius:999px; font-size:12px; font-weight:700; }
  .pill.ok { background:var(--ok-bg); color:var(--ok); }
  .pill.warn { background:var(--warn-bg); color:var(--warn); }
  .pill.fail { background:var(--fail-bg); color:var(--fail); }
  .pill.info { background:var(--line); color:var(--muted); }
</style>
</head>
<body>
<main>
  <h1>Database check</h1>
  <div class="meta">Site folder $(Enc $SitePath) &middot; $(Enc $env:COMPUTERNAME) &middot; $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') &middot; passwords are never shown</div>
  <div class="summary $summaryClass">$summary</div>
  <div class="card">
    <table>
      <thead><tr><th>Status</th><th>Check</th><th>Result</th><th>How to fix</th></tr></thead>
      <tbody>
        $($tr -join "`n        ")
      </tbody>
    </table>
  </div>
</main>
</body>
</html>
"@

Set-Content -Path $Report -Value $html -Encoding UTF8
Write-Host "$summary. Report: $Report"
Start-Process $Report
