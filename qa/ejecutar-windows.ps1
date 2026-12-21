param(
    [string]$ReleaseDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'),
    [string]$ReportDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'entrega'),
    [string]$Python = 'python',
    [switch]$TrustAcademicCertificate,
    [switch]$SoftwareRenderer
)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:LOCALAPPDATA 'AeroArena3D_QA_Final'
New-Item -ItemType Directory -Force $work, $ReportDir | Out-Null
$localDist = Join-Path $work 'dist'
New-Item -ItemType Directory -Force $localDist, (Join-Path $localDist 'win-x64') | Out-Null
Start-Transcript (Join-Path $ReportDir 'ejecucion_windows.txt') -Force
try {
    Copy-Item (Join-Path $ReleaseDir 'win-x64\*') (Join-Path $localDist 'win-x64') -Recurse -Force
    Copy-Item (Join-Path $ReleaseDir 'Instalar_AeroArena3D.exe'),(Join-Path $ReleaseDir 'CertificadoAeroArena3D.cer') $localDist -Force
    Copy-Item (Join-Path $project 'test_preproduccion_aviones.py') $work -Force
    Copy-Item (Join-Path $PSScriptRoot 'requirements.txt') $work -Force
    $cert = Join-Path $localDist 'CertificadoAeroArena3D.cer'
    if ($TrustAcademicCertificate) {
        $thumb=(New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cert)).Thumbprint
        if (-not (Test-Path "Cert:\CurrentUser\Root\$thumb")) { Import-Certificate -FilePath $cert -CertStoreLocation Cert:\CurrentUser\Root | Out-Null }
        if (-not (Test-Path "Cert:\CurrentUser\TrustedPublisher\$thumb")) { Import-Certificate -FilePath $cert -CertStoreLocation Cert:\CurrentUser\TrustedPublisher | Out-Null }
    }
    & $Python -m pip install -r (Join-Path $work 'requirements.txt')
    if ($LASTEXITCODE -ne 0) { throw 'No se instalaron las dependencias de pytest.' }
    $env:AEROARENA_TEST_EXE=Join-Path $localDist 'win-x64\AeroArena3D.exe'
    $env:AEROARENA_INSTALLER=Join-Path $localDist 'Instalar_AeroArena3D.exe'
    $env:AEROARENA_EVIDENCE=Join-Path $ReportDir 'evidencias\windows'
    if ($SoftwareRenderer) { $env:AEROARENA_SOFTWARE_RENDERER='1' }
    Get-AuthenticodeSignature $env:AEROARENA_TEST_EXE,$env:AEROARENA_INSTALLER | Select-Object Path,Status,StatusMessage,@{Name='Signer';Expression={$_.SignerCertificate.Subject}},@{Name='Timestamp';Expression={$_.TimeStamperCertificate.Subject}} | Format-List | Out-File (Join-Path $ReportDir 'firmas_windows.txt') -Encoding utf8
    & {
        Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,OSArchitecture | Format-List
        'SDKs instalados antes de la prueba:'
        if(Get-Command dotnet -ErrorAction SilentlyContinue){dotnet --list-sdks}else{'dotnet no encontrado'}
        'Visual Studio:'
        Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue | Get-ItemProperty | Where-Object {$_.DisplayName -match 'Visual Studio (Community|Professional|Enterprise|Build Tools)'} | Select-Object DisplayName
    } | Out-File (Join-Path $ReportDir 'entorno_windows.txt') -Encoding utf8
    Set-Location $work
    $ErrorActionPreference='Continue'
    & $Python -m pytest test_preproduccion_aviones.py -v -s "--html=$(Join-Path $ReportDir 'reporte_calidad_final.html')" --self-contained-html 2>&1 | Tee-Object -FilePath (Join-Path $ReportDir 'pytest_windows.txt')
    $code=$LASTEXITCODE
    Set-Content (Join-Path $ReportDir 'resultado_windows.txt') $code -Encoding ascii
    exit $code
} catch {
    $_ | Out-File (Join-Path $ReportDir 'error_windows.txt') -Encoding utf8
    throw
} finally { Stop-Transcript }
