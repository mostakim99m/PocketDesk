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
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Create a desktop shortcut"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION DesktopShortcut
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED   ; runs in the background: a desktop shortcut is rarely needed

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
  nsExec::Exec 'sc stop PocketDesk'
  Sleep 1500
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  SetOutPath "$INSTDIR"
  File "..\pc\out\${EXE}"
  File "..\pc\out\PocketDesk.exe.config"
  WriteUninstaller "$INSTDIR\Uninstall PocketDesk.exe"
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}"

  ; phones connect to this PC: let them through the firewall (only this program, on any network, Tailscale included)
  nsExec::Exec 'netsh advfirewall firewall delete rule name="PocketDesk"'
  nsExec::Exec 'netsh advfirewall firewall add rule name="PocketDesk" dir=in action=allow program="$INSTDIR\${EXE}" enable=yes profile=any'

  ; the service: keeps PocketDesk running for phones, on the lock screen and in UAC prompts too
  nsExec::Exec 'sc delete PocketDesk'
  nsExec::Exec 'sc create PocketDesk binPath= "\"$INSTDIR\${EXE}\" -service" start= auto DisplayName= "PocketDesk"'
  nsExec::Exec 'sc description PocketDesk "Lets your paired phones see and control this PC, the lock screen included."'
  nsExec::Exec 'sc failure PocketDesk reset= 60 actions= restart/5000/restart/5000/restart/30000'
  ; Ctrl+Alt+Del from the phone: Windows lets services send it only when this is 1 or 3
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" "SoftwareSASGeneration"
  IntCmp $0 1 sasok
  IntCmp $0 3 sasok
  IntCmp $0 2 0 sasset sasset
    WriteRegDWORD HKLM "SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" "SoftwareSASGeneration" 3
    Goto sasok
  sasset:
    WriteRegDWORD HKLM "SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" "SoftwareSASGeneration" 1
  sasok:
  nsExec::Exec 'sc start PocketDesk'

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
  nsExec::Exec 'sc stop PocketDesk'
  Sleep 1500
  nsExec::Exec 'sc delete PocketDesk'
  nsExec::Exec 'taskkill /F /IM ${EXE}'
  RMDir /r "$APPDATA\PocketDesk"   ; all-users AppData = ProgramData: the paired phones of the service
  nsExec::Exec 'netsh advfirewall firewall delete rule name="PocketDesk"'
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PocketDesk"
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "${UNKEY}"
SectionEnd

; ticked on the last page
Function DesktopShortcut
  SetShellVarContext all
  CreateShortCut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
FunctionEnd
