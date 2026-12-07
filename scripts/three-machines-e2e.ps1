# Simulates the three-machine deployment on ONE Docker host and checks that an alert crosses the whole flow:
#   ./scripts/three-machines-e2e.ps1                       # Docker Desktop (Windows/Mac)
#   ./scripts/three-machines-e2e.ps1 -HostAddress 192.168.0.10   # Linux: an address of this host that containers can reach
#
# The three compose files (middleware, backend, frontend) are three Compose projects, so each one gets its own Docker
# network and its services cannot resolve each other by name. They are linked only by the addresses in the variables
# (PULSAR_URL, PULSAR_ADMIN_URL, API_URL), pointing at ports the other "machine" publishes on the host.
# Needs about 4 GB of free RAM for Pulsar and must not run together with the local stack (docker compose down first).
# Uses ports 6650 and 8080 (Pulsar), 8100 (API), 3100 (interface) and 8125 (Mailpit).
param(
    [string]$HostAddress = 'host.docker.internal',
    [switch]$Keep,   # leave the three projects running (and their data) when finished
    [int]$FrontendPort = 3100,
    [int]$ApiPort = 8100,
    [int]$MailPort = 8125
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

$base = "http://localhost:$FrontendPort"
$mail = "http://localhost:$MailPort"
$demoEmail = 'demo@pulsar.example'
$demoPassword = 'demo12345'
$started = [DateTimeOffset]::UtcNow

function Step($text) { Write-Host "`n--- $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "  ok: $text" -ForegroundColor Green }
function Fail($text) { throw "FAILED: $text" }

# Runs a native command and returns its exit code without raising on stderr output or a failure.
function Exit-Code([scriptblock]$command) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $command *> $null; return $LASTEXITCODE } finally { $ErrorActionPreference = $previous }
}

function Wait-Until([string]$what, [int]$seconds, [scriptblock]$condition) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    do {
        try { $result = & $condition; if ($result) { return $result } } catch { }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deadline)
    Fail "timed out after $seconds s waiting for: $what"
}

if (docker ps --filter 'label=com.docker.compose.project=pulsar-investimentos' -q) {
    Fail 'the local stack (docker compose up) is running: two Pulsars are too heavy. Run "docker compose down" (or stop) first.'
}

# What each "machine" would have in its .env. Kept outside the repository.
$envFile = Join-Path ([IO.Path]::GetTempPath()) "pulsar-three-machines-$PID.env"
@"
PULSAR_ADVERTISED_ADDRESS=$HostAddress
PULSAR_URL=pulsar://${HostAddress}:6650
PULSAR_ADMIN_URL=http://${HostAddress}:8080
API_URL=http://${HostAddress}:$ApiPort
API_PORT=$ApiPort
FRONTEND_PORT=$FrontendPort
MAILPIT_PORT=$MailPort
APP_URL=http://localhost:$FrontendPort
SEED_DEMO=true
ENABLE_QUOTE_SIMULATION=true
SIMULATED_INTERVAL_SECONDS=2
"@ | Set-Content -Path $envFile -Encoding ascii

function Compose([string]$file, [string[]]$arguments) {
    # Compose prints its progress on stderr, which Windows PowerShell 5.1 would treat as an error: only the exit code counts.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { docker compose --env-file $envFile -f $file @arguments *>&1 | Out-Host } finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) { Fail "docker compose -f $file $($arguments -join ' ')" }
}

# The frontend's nginx and Postgres' own users are separate machines: this is the session of the demo user.
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Get-Csrf { [uri]::UnescapeDataString(($session.Cookies.GetCookies($base) | Where-Object Name -eq 'XSRF-TOKEN').Value) }
function Api($method, $path, $body = $null) {
    $arguments = @{ Method = $method; Uri = "$base$path"; WebSession = $session; UseBasicParsing = $true
                    Headers = @{ 'X-XSRF-TOKEN' = (Get-Csrf); Origin = $base } }
    if ($null -ne $body) { $arguments.Body = ($body | ConvertTo-Json -Compress); $arguments.ContentType = 'application/json' }
    $response = Invoke-WebRequest @arguments
    if ($response.Content) {
        # Windows PowerShell 5.1 pipes a JSON array as ONE object; assigning it first makes the output unroll it.
        $parsed = $response.Content | ConvertFrom-Json
        $parsed
    }
}

try {
    Step '1. middleware machine: Apache Pulsar'
    Compose 'docker-compose.middleware.yml' @('up', '-d', '--wait', '--wait-timeout', '300')
    Ok "Pulsar answers on ${HostAddress}:6650 and :8080"

    Step '2. backend machine: Postgres, Mailpit, API, ingestor, cep-worker, notifier'
    Compose 'docker-compose.backend.yml' @('up', '--build', '-d', '--wait', '--wait-timeout', '300')
    Ok 'all backend services are healthy (they reached Pulsar only through PULSAR_URL / PULSAR_ADMIN_URL)'

    Step '3. frontend machine: nginx'
    Compose 'docker-compose.frontend.yml' @('up', '--build', '-d', '--wait', '--wait-timeout', '300')
    Ok "interface at $base"

    Step '4. the machines are separate networks, linked only by addresses'
    $networks = foreach ($project in 'pulsar-middleware', 'pulsar-backend', 'pulsar-frontend') {
        docker network ls --filter "label=com.docker.compose.project=$project" --format '{{.Name}}'
    }
    if (@($networks).Count -ne 3 -or @($networks | Select-Object -Unique).Count -ne 3) { Fail "expected 3 different networks, got: $networks" }
    Ok "networks: $($networks -join ', ')"
    # Names that exist only inside another machine must not resolve here.
    $frontendFile = 'docker-compose.frontend.yml'; $backendFile = 'docker-compose.backend.yml'
    if ((Exit-Code { docker compose --env-file $envFile -f $frontendFile exec -T frontend wget -q -T 3 -O- http://api:8080/health }) -eq 0) {
        Fail 'the frontend reached "api" by name: the machines share a network'
    }
    if ((Exit-Code { docker compose --env-file $envFile -f $backendFile exec -T api wget -q -T 3 -O- http://pulsar:8080/admin/v2/brokers/health }) -eq 0) {
        Fail 'the backend reached "pulsar" by name: the machines share a network'
    }
    Ok 'frontend cannot resolve "api" and backend cannot resolve "pulsar" by name'

    Step '5. sign in through the frontend (the browser path) as the demo user'
    # Also leaves the CSRF cookie in the session, which the login POST echoes in a header.
    Wait-Until 'the API through the frontend' 120 { (Invoke-WebRequest "$base/api/auth/csrf" -WebSession $session -UseBasicParsing).StatusCode -eq 200 } | Out-Null
    $me = Api POST '/api/auth/login' @{ email = $demoEmail; password = $demoPassword }
    if (-not $me.emailConfirmed) { Fail 'the demo user should be confirmed' }
    $price = @(Api GET '/api/subscriptions/price')
    $target = $price | Where-Object { $_.asset -eq 'PETR4' -and $_.rule -eq 'gte' } | Select-Object -First 1
    if (-not $target) { Fail 'the demo user has no PETR4 gte subscription (SEED_DEMO)' }
    Ok "signed in as $($me.email); PETR4 >= $($target.targetPrice) is a demo subscription"

    Step '6. the Pulsar Function of the subscription runs on the middleware machine'
    # The Admin API of the middleware machine, as its own host sees it.
    $status = Wait-Until "Function $($target.functionName) running" 240 {
        $s = Invoke-RestMethod "http://localhost:8080/admin/v3/functions/public/default/$($target.functionName)/status"
        if ($s.numRunning -ge 1) { $s }
    }
    Ok "$($target.functionName): numRunning=$($status.numRunning)"

    Step '7. the ingestor (backend) polls the asset wanted through the middleware topic'
    $quote = Wait-Until 'a simulated PETR4 quote' 120 {
        Api GET '/api/quotes/latest' | Where-Object { $_.asset -eq 'PETR4' -and $_.source -eq 'simulated' } | Select-Object -First 1
    }
    Ok "PETR4 $($quote.price) (source $($quote.source)) arrived through raw-opportunities"

    Step '8. one alert crosses the whole flow'
    # Quote -> raw-opportunities -> Function -> alerts-price -> API (Postgres, SignalR) and notifier (e-mail).
    # Each attempt goes below the target and then above it; a retry only covers the simulator moving in between.
    $alert = $null
    foreach ($attempt in 1..3) {
        Api POST '/api/quotes/simulate' @{ asset = 'PETR4'; price = 35 } | Out-Null
        Start-Sleep -Seconds 1
        Api POST '/api/quotes/simulate' @{ asset = 'PETR4'; price = 45 } | Out-Null
        $alert = try {
            Wait-Until 'the price alert in the history' 40 {
                (Api GET '/api/alerts?pageSize=20').items |
                    Where-Object { $_.kind -eq 'price' -and $_.source -eq 'manual' -and $_.price -eq 45 -and $_.subscriptionId -eq $target.id } |
                    Select-Object -First 1
            }
        } catch { $null }
        if ($alert) { break }
        Write-Host "  attempt $attempt produced no alert, trying again"
    }
    if (-not $alert) { Fail 'no alert reached the API after 3 attempts' }
    Ok "alert $($alert.id.Substring(0, 12))…: PETR4 $($alert.details.previousPrice) -> $($alert.price), crossed $($alert.details.rule) $($alert.details.targetPrice)"

    Step '9. the notifier (backend) sent the e-mail, delivered to Mailpit'
    $message = Wait-Until 'the alert e-mail' 90 {
        (Invoke-RestMethod "$mail/api/v1/search?query=to:$demoEmail").messages |
            Where-Object { $_.Subject -like '*PETR4*' -and [DateTimeOffset]$_.Created -gt $started } | Select-Object -First 1
    }
    Ok "e-mail '$($message.Subject)' in $mail"

    Write-Host "`nPASSED: a quote went from the frontend machine through the backend and the middleware and back as an alert and an e-mail." -ForegroundColor Green
}
finally {
    if ($Keep) {
        Write-Host "`nLeft running (-Keep): $base, $mail. Remove with: docker compose -f docker-compose.frontend.yml down -v; ...backend...; ...middleware... (use --env-file $envFile)"
    } else {
        Step 'cleaning up the three projects (volumes included)'
        foreach ($file in 'docker-compose.frontend.yml', 'docker-compose.backend.yml', 'docker-compose.middleware.yml') {
            Exit-Code { docker compose --env-file $envFile -f $file down -v --remove-orphans } | Out-Null
        }
        Remove-Item $envFile -ErrorAction SilentlyContinue
    }
}
