# Compila, testa e atualiza a pasta dist. Use -SemTeste para pular o autoteste.
param([switch]$SemTeste)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

if (Get-Process Monolito -ErrorAction SilentlyContinue) { throw 'Feche o Monolito antes de atualizar.' }

dotnet publish (Join-Path $root 'src\Monolito\Monolito.csproj') -c Release -o $dist --nologo
if ($LASTEXITCODE -ne 0) { throw 'A compilação falhou.' }

if (-not $SemTeste) {
    $out = Join-Path $env:TEMP ('monolito-teste-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Force $out | Out-Null
    $p = Start-Process (Join-Path $dist 'Monolito.exe') -ArgumentList '--selftest', "`"$out`"" -PassThru
    $null = $p.Handle
    $p.WaitForExit()
    Get-Content (Join-Path $out 'report.txt') -Encoding utf8
    if ($p.ExitCode -ne 0) { throw "O autoteste falhou. Detalhes em $out" }
}
Write-Host "`nPronto: $dist\Monolito.exe"
