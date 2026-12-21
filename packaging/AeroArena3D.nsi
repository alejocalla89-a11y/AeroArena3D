Unicode true
SetCompressor /SOLID lzma
Name "AeroArena3D 1.0.0"
OutFile "${INSTALLER}"
InstallDir "$LOCALAPPDATA\Programs\AeroArena3D"
RequestExecutionLevel user
BrandingText "AeroArena3D - Universidad Nacional de Juliaca"
VIProductVersion "1.0.0.0"
VIAddVersionKey /LANG=1033 "ProductName" "AeroArena3D"
VIAddVersionKey /LANG=1033 "FileDescription" "Instalador de AeroArena3D"
VIAddVersionKey /LANG=1033 "FileVersion" "1.0.0"
VIAddVersionKey /LANG=1033 "ProductVersion" "1.0.0"
Icon "${ICON}"
UninstallIcon "${ICON}"
!include "MUI2.nsh"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Spanish"

Section "AeroArena3D" SEC_GAME
  SetOutPath "$INSTDIR"
  File /r "${PUBLISH}\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\AeroArena3D"
  CreateShortcut "$SMPROGRAMS\AeroArena3D\AeroArena3D.lnk" "$INSTDIR\AeroArena3D.exe" "" "$INSTDIR\AeroArena3D.exe"
  CreateShortcut "$SMPROGRAMS\AeroArena3D\Desinstalar.lnk" "$INSTDIR\Uninstall.exe"
  CreateShortcut "$DESKTOP\AeroArena3D.lnk" "$INSTDIR\AeroArena3D.exe" "" "$INSTDIR\AeroArena3D.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "DisplayName" "AeroArena3D"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "DisplayVersion" "1.0.0"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "Publisher" "Equipo AeroArena3D - UNAJ"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "UninstallString" '$"$INSTDIR\Uninstall.exe$"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Delete "$DESKTOP\AeroArena3D.lnk"
  Delete "$SMPROGRAMS\AeroArena3D\AeroArena3D.lnk"
  Delete "$SMPROGRAMS\AeroArena3D\Desinstalar.lnk"
  RMDir "$SMPROGRAMS\AeroArena3D"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroArena3D"
  !include "${UNINSTALL_MANIFEST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
