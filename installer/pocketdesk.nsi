; PocketDesk installer (for all users; needs administrator rights once, to let phones through the Windows firewall)
Unicode true
SetCompressor /SOLID lzma
!include "MUI2.nsh"

!define APP      "PocketDesk"
!ifndef VERSION
  !define VERSION "1.0"  ; the GitHub workflow passes /DVERSION from the VERSION file
!endif
!define EXE      "PocketDesk.exe"
!define UNKEY    "Software\Microsoft\Windows\CurrentVersion\Uninstall\PocketDesk"

Name "${APP}"
OutFile "..\dist\PocketDesk-Setup-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\PocketDesk"
InstallDirRegKey HKLM "${UNKEY}" "InstallLocation"
RequestExecutionLevel admin
BrandingText "${APP} ${VERSION}"

!ifndef VIVERSION
  !define VIVERSION "${VERSION}.0.0"  ; four parts, as Windows wants them
!endif
VIProductVersion "${VIVERSION}"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Developed by Mostakim Alam"
VIAddVersionKey "CompanyName" "Mostakim Alam"

!define MUI_ICON   "..\pc\pocketdesk.ico"
!define MUI_UNICON "..\pc\pocketdesk.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Start PocketDesk now"
!define MUI_FINISHPAGE_RUN_FUNCTION StartApp

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; started through Explorer, so it runs as the signed-in user and not as administrator
Function StartApp
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Section "Install"
  SetShellVarContext all
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  SetOutPath "$INSTDIR"
  File "..\pc\out\${EXE}"
  File "..\pc\out\PocketDesk.exe.config"
  WriteUninstaller "$INSTDIR\Uninstall PocketDesk.exe"
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}"

  ; phones connect to this PC: let them through the firewall (only this program, on any network, Tailscale included)
  nsExec::Exec 'netsh advfirewall firewall delete rule name="PocketDesk"'
  nsExec::Exec 'netsh advfirewall firewall add rule name="PocketDesk" dir=in action=allow program="$INSTDIR\${EXE}" enable=yes profile=any'

  WriteRegStr HKLM "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNKEY}" "Publisher" "Mostakim Alam"
  WriteRegStr HKLM "${UNKEY}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKLM "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall PocketDesk.exe"'
  WriteRegDWORD HKLM "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNKEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetShellVarContext all
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  nsExec::Exec 'netsh advfirewall firewall delete rule name="PocketDesk"'
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PocketDesk"
  Delete "$SMPROGRAMS\${APP}.lnk"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "${UNKEY}"
SectionEnd
