param(
    [ValidateSet("OfflineDemo", "OllamaPostgres")]
    [string]$Mode = "OfflineDemo"
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot

Write-Host "=====================================================" -ForegroundColor Cyan
Write-Host "  PortfolioAi Local Launcher (Mode: $Mode)" -ForegroundColor Cyan
Write-Host "=====================================================" -ForegroundColor Cyan

if ($Mode -eq "OllamaPostgres") {
    $env:Ai__Provider = "Ollama"
    $env:Storage__Provider = "Postgres"
    Write-Host "[1/3] Checking Docker services (postgres + ollama)..." -ForegroundColor Yellow
    docker compose -f "$Root\docker-compose.yml" up -d
} else {
    $env:Ai__Provider = "OfflineDemo"
    $env:Storage__Provider = "InMemory"
    Write-Host "[1/3] Using OfflineDemo + InMemory mode (no Docker/Ollama required)." -ForegroundColor Green
}

Write-Host "[2/3] Starting PortfolioAi.Api on http://localhost:5080 ..." -ForegroundColor Yellow
Start-Process powershell -ArgumentList @(
    "-NoExit",
    "-Command",
    "Set-Location '$Root'; `$env:Ai__Provider='$env:Ai__Provider'; `$env:Storage__Provider='$env:Storage__Provider'; dotnet run --project src/PortfolioAi.Api --launch-profile http"
)

Write-Host "[3/3] Starting Angular Studio on http://localhost:4200 ..." -ForegroundColor Yellow
Start-Process powershell -ArgumentList @(
    "-NoExit",
    "-Command",
    "Set-Location '$Root\apps\web'; npx ng serve --port 4200 --open"
)

Write-Host ""
Write-Host "Done! Open http://localhost:4200 once Angular finishes compiling." -ForegroundColor Green
Write-Host "API Health: http://localhost:5080/health" -ForegroundColor DarkGray
Write-Host "OpenAPI:    http://localhost:5080/openapi/v1.json" -ForegroundColor DarkGray
