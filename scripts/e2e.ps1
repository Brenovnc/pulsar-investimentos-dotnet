# End-to-end check through the frontend's nginx (same path as the browser), with the stack running:
#   docker compose up --build -d
#   ./scripts/e2e.ps1                         # or: ./scripts/e2e.ps1 -BaseUrl http://IP_OF_FRONTEND:3000
# Registers a new user, creates a price and a pattern subscription for VALE3, simulates quotes that cross the price
# target and checks the per-user limit. Watch meanwhile: docker compose logs -f ingestor cep-worker
param([string]$BaseUrl = 'http://localhost:3000')

$ErrorActionPreference = 'Stop'
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession

function Get-Csrf { [uri]::UnescapeDataString(($session.Cookies.GetCookies($BaseUrl) | Where-Object Name -eq 'XSRF-TOKEN').Value) }

function Send-Json($method, $path, $body) {
    try {
        $r = Invoke-WebRequest -Method $method -Uri "$BaseUrl$path" -WebSession $session -ContentType 'application/json' `
            -Headers @{ 'X-XSRF-TOKEN' = (Get-Csrf) } -Body ($body | ConvertTo-Json -Compress) -UseBasicParsing
        return [pscustomobject]@{ Code = [int]$r.StatusCode; Body = $r.Content }
    } catch {
        $response = $_.Exception.Response
        if ($null -eq $response) { throw }
        $reader = New-Object System.IO.StreamReader($response.GetResponseStream())
        return [pscustomobject]@{ Code = [int]$response.StatusCode; Body = $reader.ReadToEnd() }
    }
}

Invoke-WebRequest -Uri "$BaseUrl/api/auth/csrf" -WebSession $session -UseBasicParsing | Out-Null
$r = Send-Json POST '/api/auth/register' @{ email = "demo$(Get-Random)@example.com"; password = 'password123' }
"register: $($r.Code)"

$r = Send-Json POST '/api/subscriptions/price' @{ asset = 'vale3.sa'; rule = 'gte'; targetPrice = 70 }
"price subscription (vale3.sa, normalized to VALE3): $($r.Code) $($r.Body)"
$r = Send-Json POST '/api/subscriptions/pattern' @{ asset = 'VALE3'; pattern = 'consecutive_drops'; count = 3 }
"pattern subscription (VALE3): $($r.Code) $($r.Body)"

"waiting 12 s for the Function to start and a few simulated VALE3 quotes..."
Start-Sleep -Seconds 12

# Crossing the target of the price subscription (gte 70): below -> above fires once; staying above does not.
$r = Send-Json POST '/api/quotes/simulate' @{ asset = 'VALE3'; price = 65 }
"simulate VALE3 65 (expect 202, below the target: no alert): $($r.Code) $($r.Body)"
$r = Send-Json POST '/api/quotes/simulate' @{ asset = 'VALE3'; price = 75 }
"simulate VALE3 75 (expect 202, previousPrice ~65: crosses 70, ALERT on alerts-price): $($r.Code) $($r.Body)"
$r = Send-Json POST '/api/quotes/simulate' @{ asset = 'VALE3'; price = 76 }
"simulate VALE3 76 (expect 202, already above: no new alert): $($r.Code) $($r.Body)"
$r = Send-Json POST '/api/quotes/simulate' @{ asset = 'ITUB4'; price = 30 }
"simulate ITUB4, not monitored (expect 400): $($r.Code) $($r.Body)"

# Default limit: 6 per minute and user; the four calls above (even the rejected one) already count.
$codes = 1..3 | ForEach-Object { (Send-Json POST '/api/quotes/simulate' @{ asset = 'VALE3'; price = 76 }).Code }
"3 more simulations (expect 202, 202, 429): $($codes -join ', ')"
# The API stores alerts from alerts-price/alerts-cep (simulated quotes may also fire the pattern subscription).
$priceAlerts = @()
for ($i = 0; $i -lt 15 -and $priceAlerts.Count -eq 0; $i++) {
    Start-Sleep -Seconds 1
    $alerts = (Invoke-WebRequest -Uri "$BaseUrl/api/alerts" -WebSession $session -UseBasicParsing).Content | ConvertFrom-Json
    $priceAlerts = @($alerts.items | Where-Object kind -eq 'price')
}
"alert history (expect the price alert 65 -> 75; a simulated quote in between can make a later one cross again):$($priceAlerts.Count) $(($priceAlerts | ConvertTo-Json -Compress -Depth 5))"
"see the alert: docker compose exec pulsar bin/pulsar-client consume -s inspect -m NonDurable -p Earliest -n 0 persistent://public/default/alerts-price  (Ctrl+C to stop)"
