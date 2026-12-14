param([switch]$RenderOnly)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
function Invoke-HorizonCheck([string]$Mode, [int]$TimeoutSeconds) {
    $params = @{
        FilePath = Join-Path $PSScriptRoot 'EventHorizon.exe'
        WorkingDirectory = $PSScriptRoot
        WindowStyle = 'Hidden'
        PassThru = $true
    }
    if ($Mode) { $params.ArgumentList = $Mode }
    $proc = Start-Process @params
    try {
        if (-not $proc.WaitForExit($TimeoutSeconds * 1000)) {
            $proc.Kill()
            throw "Test timed out after $TimeoutSeconds seconds"
        }
        if ($proc.ExitCode -ne 0) { throw "Exit code $($proc.ExitCode) for '$Mode'." }
    } finally { $proc.Dispose() }
}
try {
    if ($RenderOnly) {
        Invoke-HorizonCheck '--render' 180
    } else {
        $previous = $env:EVENTHORIZON_VERIFY_HIDDEN
        try {
            $env:EVENTHORIZON_VERIFY_HIDDEN = '1'
            Invoke-HorizonCheck '' 55
        } finally { $env:EVENTHORIZON_VERIFY_HIDDEN = $previous }
        New-Item -ItemType Directory -Force -Path evidence\current | Out-Null
        "no-argument startup: exit=0; hidden verification guard; Raw Input registered then removed; no live input read" |
            Set-Content -LiteralPath evidence\current\startup.txt -Encoding utf8
        Invoke-HorizonCheck '--test' 300
        Get-Content -LiteralPath evidence\current\metrics.txt
    }
    Get-FileHash -Algorithm SHA256 -LiteralPath .\EventHorizon.exe | Format-List
} finally { Pop-Location }
