param([switch]$Art)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    if ($Art) {
        python art.py
        if ($LASTEXITCODE) { throw "Asset generation failed" }
        python -B escape.py
        if ($LASTEXITCODE) { throw 'Escape optics failed' }
        python -B lens.py
        if ($LASTEXITCODE) { throw 'Lens calculation failed' }
    }
    $cc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $cc /nologo /unsafe+ /optimize+ /target:winexe /platform:x64 /out:EventHorizon.exe /win32icon:horizon.ico /resource:scene.bin,scene /resource:lens.bin,lens /resource:escape.bin,escape /r:System.Drawing.dll Native.cs Scene.cs Orbit.cs Motion.cs Arc.cs Speed.cs Escape.cs Resize.cs Settings.cs Check.cs Pet.cs Probe.cs Preview.cs
    if ($LASTEXITCODE) { throw "Compilation failed" }
    Get-FileHash -LiteralPath .\EventHorizon.exe -Algorithm SHA256 | Format-List
} finally { Pop-Location }
