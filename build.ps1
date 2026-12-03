$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $PSScriptRoot 'DAC.exe'
$source = Join-Path $PSScriptRoot 'Dac.cs'
$icon = Join-Path $PSScriptRoot 'PlaylistAudioDownloader.ico'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" "/win32icon:$icon" /r:System.Windows.Forms.dll /r:System.Drawing.dll $source
if ($LASTEXITCODE -ne 0) { throw "La compilación falló ($LASTEXITCODE)." }

$test = Start-Process -FilePath $exe -ArgumentList '--smoke-test' -PassThru
if (!$test.WaitForExit(15000)) {
    Stop-Process -Id $test.Id -ErrorAction SilentlyContinue
    throw 'La prueba de arranque agotó el tiempo de espera.'
}
if ($test.ExitCode -ne 0) { throw "La prueba de arranque falló ($($test.ExitCode))." }

$bytes = [IO.File]::ReadAllBytes($exe)
$pe = [BitConverter]::ToInt32($bytes, 60)
if ([BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550 -or
    [BitConverter]::ToUInt16($bytes, $pe + 4) -ne 0x8664 -or
    [BitConverter]::ToUInt16($bytes, $pe + 24) -ne 0x20b -or
    [BitConverter]::ToUInt16($bytes, $pe + 92) -ne 2) {
    throw 'Se esperaba un ejecutable PE32+ x64 con subsistema gráfico.'
}
$hash = Get-FileHash -LiteralPath $exe -Algorithm SHA256
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'DAC.exe.sha256'), "$($hash.Hash.ToLowerInvariant())  DAC.exe`n")
Write-Output "PE32+ x64, subsistema gráfico, prueba correcta. Authenticode: $((Get-AuthenticodeSignature -FilePath $exe).Status)"
