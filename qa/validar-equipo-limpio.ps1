# Execute interactively in a Windows user-end machine, without IDE or SDK.
# This script only collects environment information; the external evaluator signs the acta.
param([string]$Output = "$PSScriptRoot\entorno_usuario_final.txt")
& {
    Get-Date -Format o
    Get-CimInstance Win32_ComputerSystem | Select-Object Manufacturer,Model,TotalPhysicalMemory | Format-List
    Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,OSArchitecture | Format-List
    'SDKs instalados:'
    if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks } else { 'dotnet no encontrado' }
    'Software de desarrollo instalado:'
    Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue | Get-ItemProperty | Where-Object { $_.DisplayName -match 'Visual Studio|\.NET.*SDK|Python' } | Select-Object DisplayName,DisplayVersion
} | Out-File $Output -Encoding utf8
