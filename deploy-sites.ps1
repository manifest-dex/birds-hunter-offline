<##
# Deploy script for Birds Hunter Installer to Freebuff Sites
# Builds the Tauri GUI and deploys to preview/production
# Requires: .freebuff/project-id, wrangler installed
#>> 

Write-Host "=== Birds Hunter Installer: Sites Deployment ===" -ForegroundColor Cyan

$projectId = Get-Content "$env:USERPROFILE\Desktop\Projects\birds-hunter-offline\.freebuff\project-id" -Raw
$siteId = "9c98c593-db68-4184-b571-8cbc163a8175"

$envName = Read-Host "Deploy to (preview/production)" -DefaultValue "preview"
if (-not $envName) { $envName = "preview" }
if ($envName -ne "preview" -and $envName -ne "production") {
    Write-Host "Invalid environment."; exit 1
}

Write-Host "Building Tauri GUI..." -ForegroundColor Yellow
cd "tauri"
bun run build 2>&1 | Out-Null
cd ..

Write-Host "Deploying to $envName environment..." -ForegroundColor Yellow
& wrangler deploy --site $siteId --env $envName 2>&1

if ($LASTEXITCODE -ne 0) {
    Write-Host "Deployment failed." -ForegroundColor Red; exit 1
}

& wrangler publish --site $siteId --env $envName 2>&1

Write-Host "Deployment complete." -ForegroundColor Green
Write-Host "URL: https://${($envName -eq 'preview' ? 'birds-hunter-installer-x261rj-preview' : 'birds-hunter-installer-x261rj').freebuff.site}"