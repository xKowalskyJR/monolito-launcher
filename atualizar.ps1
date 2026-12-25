# Baixa a versão nova do GitHub, recompila e reabre o launcher.
param([int]$EsperarPid)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root
Write-Host 'Atualizando o launcher...'
if ($EsperarPid) { Wait-Process -Id $EsperarPid -ErrorAction SilentlyContinue }
try {
    git pull --ff-only --tags
    if ($LASTEXITCODE -ne 0) { throw 'Não consegui baixar a versão nova.' }
    & (Join-Path $root 'build.ps1') -SemTeste
} catch {
    Write-Host "`nA atualização falhou: $_" -ForegroundColor Red
    Write-Host 'O launcher vai abrir na versão anterior.'
    Start-Sleep -Seconds 8
} finally {
    $exe = Get-ChildItem (Join-Path $root 'dist') -Filter *.exe | Select-Object -First 1
    if ($exe) { Start-Process $exe.FullName }
}
