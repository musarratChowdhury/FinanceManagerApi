<#
.SYNOPSIS
    Seeds a local/test FinanceManager database with dummy data.

.DESCRIPTION
    Runs sql/seed-dummy-data.sql against the CockroachDB container used for local
    development. The script is re-runnable: it deletes its own rows first, so the
    numbers are identical every time.

    All seeded rows are owned by one account, because every API read is scoped to
    the caller (CreatedBy). The account must already exist - register it through
    the app or POST /api/Authentication/register. The default owner is the local
    dev login documented in AGENTS.md ("Local DB").

.PARAMETER Email
    Email of the account that will own the seeded data. Defaults to dev@syp.local.

.PARAMETER Container
    CockroachDB container name. Defaults to fmapi-cockroach.

.PARAMETER Database
    Database name. Defaults to financedb.

.EXAMPLE
    ./db-seed.ps1

.EXAMPLE
    ./db-seed.ps1 -Email me@example.com

.NOTES
    Pair with ./db-fresh.ps1 (schema) - this script only inserts data.
#>
param(
    [string]$Email = 'dev@syp.local',
    [string]$Container = 'fmapi-cockroach',
    [string]$Database = 'financedb'
)

$ErrorActionPreference = 'Stop'

# Docker Desktop installs per-user and its bin dir is on the User PATH, which an
# already-running terminal may not have picked up.
$dockerBin = Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop\resources\bin'
if ((Test-Path $dockerBin) -and ($env:Path -notlike "*$dockerBin*")) {
    $env:Path = "$env:Path;$dockerBin"
}

function Fail($msg) {
    Write-Error $msg
    exit 1
}

$sqlPath = Join-Path $PSScriptRoot 'sql\seed-dummy-data.sql'
if (-not (Test-Path $sqlPath)) {
    Fail "Seed script not found at $sqlPath"
}

Write-Host '[1/4] Checking the container...'
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    Fail 'docker is not on PATH. Start Docker Desktop and re-run.'
}

$running = docker ps --filter "name=^${Container}$" --format '{{.Names}}' 2>$null
if ($running -ne $Container) {
    Fail "Container '$Container' is not running. Start it with: docker compose -f docker-compose.dev.yml up -d"
}

if ($Email -match "'") {
    Fail "The email must not contain a single quote."
}

Write-Host "[2/4] Preparing SQL for owner '$Email'..."
$sql = Get-Content -Raw $sqlPath
$sql = $sql.Replace('__SEED_EMAIL__', $Email)

Write-Host "[3/4] Applying seed to '$Database'..."

# Native commands write progress to stderr; keep Stop from turning that into a
# terminating error and read the exit code instead.
$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'SilentlyContinue'
try {
    $output = $sql | docker exec -i $Container ./cockroach sql --insecure -d $Database 2>&1
    $exit = $LASTEXITCODE
} finally {
    $ErrorActionPreference = $prevPref
}

$output | ForEach-Object { Write-Host ('    ' + $_) }

if ($exit -ne 0) {
    Write-Host ''
    Fail "Seeding failed (exit $exit). The error above names the statement that broke; nothing is half-applied because the delete and inserts run in order."
}

Write-Host ''
Write-Host "[4/4] Done. Sign in as $Email and open http://localhost:4200/dashboard"
Write-Host '     Budgets:  /budgets   Expenses: /expenses   Cash flow: /cash-flow'
Write-Host ''
Write-Host '     To remove the seeded rows, run the DELETE block at the top of'
Write-Host '     sql\seed-dummy-data.sql (it targets only the reserved id ranges).'
