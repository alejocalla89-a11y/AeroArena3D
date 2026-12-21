param(
    [string]$ReleaseDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'),
    [string]$ReportDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'entrega\evidencias\verificacion_portable')
)
$ErrorActionPreference = 'Stop'
$report = $ReportDir
New-Item -ItemType Directory -Force $report | Out-Null
$work = (Resolve-Path $ReleaseDir).Path
$original = 'B069FD9772D21C56F9D8F744636E400438C28446'
$certs = @(Get-ChildItem Cert:\CurrentUser\My,Cert:\LocalMachine\My | Where-Object Thumbprint -eq $original | Select-Object Subject,Thumbprint,HasPrivateKey,PSParentPath)
$certs | ConvertTo-Json | Set-Content (Join-Path $report 'certificado_original_en_vm.json') -Encoding UTF8
if ($certs.Count -eq 0) { 'Certificado original sin coincidencias en almacenes personales de la VM' | Set-Content (Join-Path $report 'certificado_original_en_vm.txt') }
Get-AuthenticodeSignature (Join-Path $work 'win-x64\AeroArena3D.exe'),(Join-Path $work 'Instalar_AeroArena3D.exe') | Select-Object Path,Status,StatusMessage,@{n='Signer';e={$_.SignerCertificate.Subject}},@{n='Timestamp';e={$_.TimeStamperCertificate.Subject}} | Format-List | Tee-Object -FilePath (Join-Path $report 'firmas.txt')
# Verify the actual loaded runtime under an isolated process environment.
$isolated = Join-Path $env:TEMP ('AeroArenaPortable-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $isolated | Out-Null
Copy-Item (Join-Path $work 'win-x64\*') $isolated -Recurse -Force
$variableNames = @('PATH','DOTNET_ROOT','AEROARENA_SOFTWARE_RENDERER','AEROARENA_DATA_DIR','AEROARENA_QA_STATE')
$previousEnvironment = @{}
foreach ($name in $variableNames) { $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
$env:PATH = Join-Path $env:SystemRoot 'System32'
$env:DOTNET_ROOT = Join-Path $isolated 'runtime-no-instalado'
$env:AEROARENA_SOFTWARE_RENDERER = '1'
$env:AEROARENA_DATA_DIR = Join-Path $isolated 'datos'
$env:AEROARENA_QA_STATE = Join-Path $isolated 'estado.json'
$process = $null
try {
  $process = Start-Process (Join-Path $isolated 'AeroArena3D.exe') -WorkingDirectory $isolated -PassThru
  $ready = $false
  $limit = (Get-Date).AddSeconds(90)
  do {
    Start-Sleep -Milliseconds 300
    $process.Refresh()
    if ($process.HasExited) { throw "El juego terminó con código $($process.ExitCode)" }
    if (Test-Path $env:AEROARENA_QA_STATE) {
      try { $ready = (Get-Content $env:AEROARENA_QA_STATE -Raw | ConvertFrom-Json).ready } catch { }
    }
  } until ($ready -or (Get-Date) -ge $limit)
  if (-not $ready) { throw 'El cliente no finalizó la carga' }
  $runtime = @(Get-Process -Id $process.Id -Module | Where-Object ModuleName -in @('coreclr.dll','hostfxr.dll','hostpolicy.dll','clrjit.dll','SDL2.dll','openal.dll') | Select-Object ModuleName,FileName)
  foreach ($name in @('coreclr.dll','clrjit.dll','SDL2.dll')) {
    if (-not ($runtime | Where-Object { $_.ModuleName -eq $name -and $_.FileName.StartsWith($isolated,[StringComparison]::OrdinalIgnoreCase) })) { throw "No se comprobó $name desde la carpeta portable" }
  }
  $runtime | Format-Table -AutoSize | Tee-Object -FilePath (Join-Path $report 'modulos.txt')
  $null = $process.CloseMainWindow()
  if (-not $process.WaitForExit(15000)) { throw 'El cliente no cerró normalmente' }
  if ($process.ExitCode -ne 0) { throw "Código de salida $($process.ExitCode)" }
  [pscustomobject]@{Ready=$ready;ExitCode=$process.ExitCode;DotnetInPath=[bool](Get-Command dotnet -ErrorAction SilentlyContinue);RuntimeModules=$runtime;Isolation='PATH limitado a System32 y DOTNET_ROOT inexistente; la VM cuenta con SDK instalado'} | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $report 'resultado.json') -Encoding UTF8
  'Validación portable: APROBADA; runtime y SDL2 cargados desde el paquete, cierre código 0.'
} finally {
  if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force }
  foreach ($name in $variableNames) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process') }
  Remove-Item -LiteralPath $isolated -Recurse -Force
}
