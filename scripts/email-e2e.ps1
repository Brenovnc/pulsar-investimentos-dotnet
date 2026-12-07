# End-to-end check of the e-mails through the frontend's nginx and Mailpit, with the stack running:
#   docker compose up --build -d
#   ./scripts/email-e2e.ps1                   # or: ./scripts/email-e2e.ps1 -BaseUrl http://IP_OF_FRONTEND:3000 -MailUrl http://IP_OF_BACKEND:8025
# Registers a new user, opens the confirmation link from Mailpit, creates a price subscription (PETR4 gte 50),
# simulates 45 then 55 and prints the alert e-mail. Needs SMTP pointing to Mailpit (the default).
param([string]$BaseUrl = 'http://localhost:3000', [string]$MailUrl = 'http://localhost:8025')
$ErrorActionPreference = 'Stop'
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Get-Csrf { [uri]::UnescapeDataString(($session.Cookies.GetCookies($BaseUrl) | Where-Object Name -eq 'XSRF-TOKEN').Value) }
function Send-Json($method, $path, $body) {
    $r = Invoke-WebRequest -Method $method -Uri "$BaseUrl$path" -WebSession $session -ContentType 'application/json' `
        -Headers @{ 'X-XSRF-TOKEN' = (Get-Csrf) } -Body ($body | ConvertTo-Json -Compress) -UseBasicParsing
    "$method $path -> $([int]$r.StatusCode) $($r.Content)"
}
function Wait-Mail($to, $subjectLike) {
    for ($i = 0; $i -lt 60; $i++) {
        $found = (Invoke-RestMethod "$MailUrl/api/v1/search?query=to:$to").messages | Where-Object Subject -like $subjectLike
        if ($found) { return Invoke-RestMethod "$MailUrl/api/v1/message/$(@($found)[0].ID)" }
        Start-Sleep -Seconds 1
    }
    throw "no e-mail '$subjectLike' to $to"
}

$email = "demo$(Get-Random)@example.com"
Invoke-WebRequest -Uri "$BaseUrl/api/auth/csrf" -WebSession $session -UseBasicParsing | Out-Null
Send-Json POST '/api/auth/register' @{ email = $email; password = 'password123' }

"--- 1. confirmation e-mail in Mailpit"
$confirm = Wait-Mail $email '*Confirme*'
"From: $($confirm.From.Name) <$($confirm.From.Address)> | To: $($confirm.To[0].Address) | Subject: $($confirm.Subject)"
$link = [regex]::Match($confirm.Text, 'http\S+/api/auth/confirm-email\?\S+').Value
"Link: $link"
$r = Invoke-WebRequest -Uri $link -WebSession $session -UseBasicParsing -MaximumRedirection 0 -ErrorAction SilentlyContinue
"GET link -> $([int]$r.StatusCode) Location: $($r.Headers.Location)"
"me: $((Invoke-WebRequest -Uri "$BaseUrl/api/auth/me" -WebSession $session -UseBasicParsing).Content)"

"--- 2. subscription and simulated quotes"
Send-Json POST '/api/subscriptions/price' @{ asset = 'PETR4'; rule = 'gte'; targetPrice = 50 }
"waiting 20 s for the Function..."
Start-Sleep -Seconds 20
Send-Json POST '/api/quotes/simulate' @{ asset = 'PETR4'; price = 45 }
Send-Json POST '/api/quotes/simulate' @{ asset = 'PETR4'; price = 55 }

"--- 3. alert e-mail in Mailpit"
$alert = Wait-Mail $email '*Alerta*'
"Subject: $($alert.Subject)"
"Date: $($alert.Date)"
"--- text part:"
$alert.Text
"--- html part has the button: $($alert.HTML -match 'Abrir o Pulsar Investimentos')"
"--- all messages to ${email}:"
(Invoke-RestMethod "$MailUrl/api/v1/search?query=to:$email").messages | ForEach-Object { "  $($_.Created)  $($_.Subject)" }
