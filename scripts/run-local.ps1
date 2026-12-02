$ErrorActionPreference = "Stop"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 10 SDK is required. Install it from https://dotnet.microsoft.com/download/dotnet/10.0"
}

$repo = Split-Path -Parent $PSScriptRoot
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:Seed__Enabled = "true"
Start-Process dotnet -ArgumentList "run --no-launch-profile --project `"$repo/src/MedicationSystem.Server`" -- --urls http://127.0.0.1:5100" -WorkingDirectory $repo
Start-Sleep -Seconds 2
Start-Process dotnet -ArgumentList "run --no-launch-profile --project `"$repo/src/MedicationSystem.Client`" -- --urls http://127.0.0.1:5101" -WorkingDirectory $repo
Start-Process dotnet -ArgumentList "run --no-launch-profile --project `"$repo/src/MedicationSystem.DeviceSimulator`" -- --urls http://127.0.0.1:5102" -WorkingDirectory $repo
Write-Host "Server: http://127.0.0.1:5100 | Client: http://127.0.0.1:5101 | Simulator: http://127.0.0.1:5102"
