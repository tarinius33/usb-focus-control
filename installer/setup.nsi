; USB Focus Control installer. Build: bash installer/build.sh
Unicode true
Target amd64-unicode
SetCompressor /SOLID lzma
!include MUI2.nsh
!include nsDialogs.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include WordFunc.nsh
!define APP "USB Focus Control"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}"
!define DATA "$LOCALAPPDATA\${APP}"
Name "${APP}"
OutFile "${APP} Setup.exe"
RequestExecutionLevel admin      ; ASCOM drivers are registered for the whole PC
InstallDir "$PROGRAMFILES64\${APP}"
ManifestDPIAware true
BrandingText "${APP} ${VERSION}"
VIProductVersion "${VERSION}.0.0"
VIAddVersionKey ProductName "${APP}"
VIAddVersionKey FileDescription "${APP} Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey LegalCopyright ""
!define MUI_ICON "focus.ico"
!define MUI_UNICON "focus.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_FINISHPAGE_TEXT_LARGE
!define MUI_ABORTWARNING

Var Old          ; version installed now, or empty
Var OldDir       ; where it was installed for one account, or empty
Var State        ; none, ok or conflict
Var Keep         ; 1 = keep settings
Var KeepRadio
Var DefRadio
Var Head
Var Body
Var Desk
Var DeskBox
Var WipeBox
Var Wipe
Var Bold

Page custom StartPage StartLeave
Page custom SettingsPage SettingsLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "${APP} ${VERSION} is installed"
!define MUI_FINISHPAGE_TEXT "In your imaging software, choose the focuser ${APP} and click the power button. The window opens by itself.$\r$\n$\r$\nYou can also open it from the Start menu."
; Through Explorer, so that it starts with normal rights and not as administrator.
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION Start
!define MUI_FINISHPAGE_RUN_TEXT "Start ${APP}"
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION Manual
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Open the manual"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
UninstPage custom un.StartPage un.StartLeave
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro ClosedFirst un
Function ${un}ClosedFirst
  again:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "${APP}") p .r0'
  ${If} $0 P<> 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "${APP} is running.$\r$\n$\r$\nDisconnect the focuser in your imaging software, close the ${APP} window, then click Retry." /SD IDCANCEL IDRETRY again
    SetErrorLevel 2
    Quit
  ${EndIf}
  ; Imaging software keeps the driver file open until it is closed itself.
  ${If} ${FileExists} "$INSTDIR\${APP} ASCOM.dll"
    ClearErrors
    FileOpen $0 "$INSTDIR\${APP} ASCOM.dll" a
    ${If} ${Errors}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Your imaging software is still using the ${APP} driver.$\r$\n$\r$\nClose your imaging software, then click Retry." /SD IDCANCEL IDRETRY again
      SetErrorLevel 2
      Quit
    ${EndIf}
    FileClose $0
  ${EndIf}
FunctionEnd
!macroend
!insertmacro ClosedFirst ""
!insertmacro ClosedFirst "un."

Function Start
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${APP}.exe"'
FunctionEnd
Function Manual
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${APP} manual.pdf"'
FunctionEnd

Function .onInit
  SetRegView 64
  StrCpy $Keep 1
  StrCpy $Desk 1
  ReadRegStr $OldDir HKCU "${KEY}" "InstallLocation"
  ReadRegStr $Old HKCU "${KEY}" "DisplayVersion"
  ReadRegStr $0 HKLM "${KEY}" "DisplayVersion"
  ${If} $0 != ""
    StrCpy $Old $0
  ${EndIf}
  ${If} $Old != ""
    StrCpy $Desk 0
    ${If} ${FileExists} "$DESKTOP\${APP}.lnk"
      StrCpy $Desk 1
    ${EndIf}
    SetShellVarContext all
    ${If} ${FileExists} "$DESKTOP\${APP}.lnk"
      StrCpy $Desk 1
    ${EndIf}
    SetShellVarContext current
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" Release
  ${If} $0 < 528040
    MessageBox MB_OK|MB_ICONSTOP "${APP} needs .NET Framework 4.8. It is part of Windows 11 and of Windows 10 since 2019. Run Windows Update, then run this setup again." /SD IDOK
    SetErrorLevel 4
    Quit
  ${EndIf}
  InitPluginsDir
  File "/oname=$PLUGINSDIR\new.exe" "${FILES}\${APP}.exe"
  Call Look
  ${If} ${Silent}
    Call ClosedFirst
  ${EndIf}
FunctionEnd

; The new program itself says whether it can use the settings on this PC. It only looks.
Function Look
  nsExec::Exec '"$PLUGINSDIR\new.exe" --check-settings "$PLUGINSDIR\report.ini"'
  Pop $0
  ReadINIStr $State "$PLUGINSDIR\report.ini" settings state
  ${If} $0 != 0
  ${OrIf} $State == ""
    MessageBox MB_OK|MB_ICONSTOP "The settings on this PC could not be checked, so nothing was installed." /SD IDOK
    SetErrorLevel 3
    Quit
  ${EndIf}
FunctionEnd

Function StartPage
  ${If} $Old == ""
    StrCpy $Head "Install ${APP} ${VERSION}"
    StrCpy $Body "New software for the USB_Focus controller, originally created by Vincent Auvray (usb-foc.us).$\r$\n$\r$\nIt needs nothing else, and works for every Windows account on this PC."
    ${If} $State != "none"
      StrCpy $Body "$Body$\r$\n$\r$\nYou have used this program on this PC before, so your settings are already here. The next page lets you keep them."
    ${EndIf}
  ${Else}
    ${VersionCompare} "${VERSION}" "$Old" $0
    ${If} $0 == 0
      StrCpy $Head "Install version ${VERSION} again"
      StrCpy $Body "Version ${VERSION} is already installed. This puts its files back as they were."
    ${ElseIf} $0 == 1
      StrCpy $Head "Update ${APP}"
      StrCpy $Body "Version $Old is installed. This updates it to version ${VERSION}."
    ${Else}
      StrCpy $Head "Go back to an older version?"
      StrCpy $Body "Version $Old is installed, and this is the older version ${VERSION}."
    ${EndIf}
    ${If} $State != "none"
      StrCpy $Body "$Body$\r$\n$\r$\nThe next page lets you choose what happens to your settings."
    ${EndIf}
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "$Head" "Close your imaging software and ${APP} first."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 78u "$Body"
  Pop $0
  ${NSD_CreateLabel} 0 82u 100% 20u "Installs to: $INSTDIR"
  Pop $0
  ${NSD_CreateCheckbox} 0 108u 100% 12u "Put a shortcut on the desktop"
  Pop $DeskBox
  ${NSD_SetState} $DeskBox $Desk
  GetDlgItem $0 $HWNDPARENT 1
  ${If} $State == "none"
    SendMessage $0 ${WM_SETTEXT} 0 "STR:Install"
  ${EndIf}
  nsDialogs::Show
FunctionEnd
Function StartLeave
  ${NSD_GetState} $DeskBox $Desk
  Call ClosedFirst
  Call Look          ; the program may have saved something while closing
FunctionEnd

Function SettingsPage
  ${If} $State == "none"
    Abort
  ${EndIf}
  CreateFont $Bold "$(^Font)" "$(^FontSize)" 700
  ReadINIStr $R1 "$PLUGINSDIR\report.ini" settings count
  ReadINIStr $R2 "$PLUGINSDIR\report.ini" settings note
  ReadINIStr $R3 "$PLUGINSDIR\report.ini" settings dropped
  ${If} $State == "conflict"
    !insertmacro MUI_HEADER_TEXT "Some settings have to change" "Nothing changes until you click Install. Cancel leaves everything as it is."
  ${Else}
    !insertmacro MUI_HEADER_TEXT "Your settings" "All of them work with this version."
  ${EndIf}
  nsDialogs::Create 1018
  Pop $0
  ${If} $State == "conflict"
    ${NSD_CreateRadioButton} 0 0 100% 11u "&Keep my settings, except the ones listed below (recommended)"
  ${Else}
    ${NSD_CreateRadioButton} 0 0 100% 11u "&Keep my settings (recommended)"
  ${EndIf}
  Pop $KeepRadio
  ${NSD_CreateRadioButton} 0 12u 100% 11u "Install the &defaults. Your old settings are saved in a file beside them."
  Pop $DefRadio
  ${If} $Keep == 1
    ${NSD_Check} $KeepRadio
  ${Else}
    ${NSD_Check} $DefRadio
  ${EndIf}
  StrCpy $R4 28
  ${If} $R2 != ""
    ${NSD_CreateLabel} 0 $R4u 100% 9u "$R2"
    Pop $0
    IntOp $R4 $R4 + 11
  ${EndIf}
  ${If} $R1 > 0
    ${NSD_CreateLabel} 0 $R4u 36% 9u "Setting"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $Bold 1
    ${NSD_CreateLabel} 36% $R4u 31% 9u "Now"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $Bold 1
    ${If} $State == "conflict"
      ${NSD_CreateLabel} 67% $R4u 33% 9u "Will become"
    ${Else}
      ${NSD_CreateLabel} 67% $R4u 33% 9u "Default"
    ${EndIf}
    Pop $0
    SendMessage $0 ${WM_SETFONT} $Bold 1
    IntOp $R4 $R4 + 11
    StrCpy $R5 0
    ${While} $R5 < $R1
      ReadINIStr $1 "$PLUGINSDIR\report.ini" settings "name$R5"
      ReadINIStr $2 "$PLUGINSDIR\report.ini" settings "now$R5"
      ${If} $State == "conflict"
        ReadINIStr $3 "$PLUGINSDIR\report.ini" settings "will$R5"
      ${Else}
        ReadINIStr $3 "$PLUGINSDIR\report.ini" settings "default$R5"
      ${EndIf}
      ${NSD_CreateLabel} 0 $R4u 36% 9u "$1"
      Pop $0
      ${NSD_CreateLabel} 36% $R4u 31% 9u "$2"
      Pop $0
      ${NSD_CreateLabel} 67% $R4u 33% 9u "$3"
      Pop $0
      IntOp $R4 $R4 + 10
      IntOp $R5 $R5 + 1
    ${EndWhile}
  ${EndIf}
  ${If} $R3 != ""
    ${NSD_CreateLabel} 0 $R4u 100% 9u "No longer used, so it will be cleared: $R3"
    Pop $0
  ${EndIf}
  GetDlgItem $0 $HWNDPARENT 1
  SendMessage $0 ${WM_SETTEXT} 0 "STR:Install"
  nsDialogs::Show
FunctionEnd
Function SettingsLeave
  ${NSD_GetState} $KeepRadio $Keep
  Call ClosedFirst
FunctionEnd

Section
  SetOutPath "$INSTDIR"
  ClearErrors
  File "${FILES}\${APP}.exe"
  File "${FILES}\${APP} ASCOM.dll"
  File "${FILES}\${APP} manual.pdf"
  File "${FILES}\LICENSE.txt"
  ; Left behind by earlier versions.
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
  RMDir /r "$INSTDIR\Source"
  Delete "$LOCALAPPDATA\${APP}\id.txt"
  RMDir /r "$LOCALAPPDATA\${APP}\window"
  SetOutPath "$INSTDIR\Source"
  File /r "${FILES}\Source\*.*"
  SetOutPath "$INSTDIR"
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "The files could not be written. Your settings have not been changed." /SD IDOK
    Abort
  ${EndIf}
  ${If} $Keep == 1
    nsExec::Exec '"$INSTDIR\${APP}.exe" --apply-settings keep'
  ${Else}
    nsExec::Exec '"$INSTDIR\${APP}.exe" --apply-settings defaults'
  ${EndIf}
  Pop $0
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "The program is installed, but its settings could not be written. Check them before moving the focuser." /SD IDOK
  ${EndIf}
  nsExec::Exec '"$INSTDIR\${APP}.exe" --register'
  Pop $0
  ${If} $0 == 10
    MessageBox MB_OK|MB_ICONINFORMATION "The ASCOM Platform is not on this PC, so your imaging software can't list the focuser yet. Install it from ascom-standards.org, then run this setup again." /SD IDOK
  ${ElseIf} $0 != 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "The program is installed, but it could not be added to ASCOM's list of focusers. Run this setup again." /SD IDOK
  ${EndIf}
  ; Load the driver once, in the way imaging software does: from a program in another folder, so nothing helps it along.
  nsExec::Exec '"$PLUGINSDIR\new.exe" --check-driver'
  Pop $0
  ${If} $0 != 0
    SetErrorLevel 3
    MessageBox MB_OK|MB_ICONEXCLAMATION "The program is installed, but Windows can't load its ASCOM driver, so imaging software won't be able to connect. The log file says why." /SD IDOK
  ${EndIf}
  ; An installation for one account, in another place.
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  ${If} $OldDir != ""
  ${AndIf} $OldDir != $INSTDIR
    Delete "$OldDir\${APP}.exe"
    Delete "$OldDir\${APP} ASCOM.dll"
    Delete "$OldDir\${APP} manual.pdf"
    Delete "$OldDir\LICENSE.txt"
    Delete "$OldDir\THIRD-PARTY-NOTICES.txt"
    Delete "$OldDir\Uninstall.exe"
    RMDir /r "$OldDir\Source"
    RMDir "$OldDir"
  ${EndIf}
  DeleteRegKey HKCU "${KEY}"
  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${APP}.exe"
  ${If} $Desk == 1
    CreateShortcut "$DESKTOP\${APP}.lnk" "$INSTDIR\${APP}.exe"
  ${Else}
    Delete "$DESKTOP\${APP}.lnk"
  ${EndIf}
  SetShellVarContext current
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${KEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${KEY}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKLM "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKLM "${KEY}" "EstimatedSize" "$0"
SectionEnd

Function un.onInit
  SetRegView 64
  StrCpy $Wipe 0
  ${If} ${Silent}
    Call un.ClosedFirst
  ${EndIf}
FunctionEnd
Function un.StartPage
  !insertmacro MUI_HEADER_TEXT "Remove ${APP}" "Close your imaging software and ${APP} first."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 24u "This removes the program, its manual and its shortcuts."
  Pop $0
  ${NSD_CreateCheckbox} 0 30u 100% 12u "Also delete my settings and logs"
  Pop $WipeBox
  nsDialogs::Show
FunctionEnd
Function un.StartLeave
  ${NSD_GetState} $WipeBox $Wipe
  Call un.ClosedFirst
FunctionEnd
Section Uninstall
  nsExec::Exec '"$INSTDIR\${APP}.exe" --unregister'
  Pop $0
  ; Only what was installed, never the whole folder: someone may have put a file of their own there.
  Delete "$INSTDIR\${APP}.exe"
  Delete "$INSTDIR\${APP} ASCOM.dll"
  Delete "$INSTDIR\${APP} manual.pdf"
  Delete "$INSTDIR\LICENSE.txt"
  !include "sources.nsh"
  RMDir "$INSTDIR\Source"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  SetShellVarContext all
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  SetShellVarContext current
  RMDir /r "$LOCALAPPDATA\${APP}\window"
  ${If} $Wipe == 1
    RMDir /r "$LOCALAPPDATA\${APP}"
  ${EndIf}
  DeleteRegKey HKLM "${KEY}"
SectionEnd
