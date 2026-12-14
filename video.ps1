param([switch]$VerifyOnly)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path evidence\current | Out-Null
    $cc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $cc /nologo /unsafe+ /optimize+ /target:winexe /platform:x64 /main:Video /out:evidence\current\Video.exe /resource:scene.bin,scene /resource:lens.bin,lens /resource:escape.bin,escape /r:System.Drawing.dll Native.cs Scene.cs Orbit.cs Motion.cs Arc.cs Speed.cs Escape.cs Resize.cs Settings.cs Check.cs Pet.cs Probe.cs Preview.cs Video.cs
    if ($LASTEXITCODE) { throw "Compilation failed" }
    $options=@{ FilePath = Join-Path $PSScriptRoot 'evidence\current\Video.exe'
                WorkingDirectory=$PSScriptRoot; WindowStyle='Hidden'; PassThru=$true }
    if($VerifyOnly){$options.ArgumentList='--verify'}
    $process=Start-Process @options
    if(-not $process.WaitForExit(600000)){ $process.Kill();throw 'Video timeout' }
    if($process.ExitCode -ne 0) {
        if(Test-Path -LiteralPath evidence\current\video-error.txt){ Get-Content evidence\current\video-error.txt }
        throw "Video export failed"
    }
    Get-Content evidence\current\video.txt
    Get-Item evidence/current/Preview.mp4 | Format-List FullName,Length
} finally {Pop-Location}
