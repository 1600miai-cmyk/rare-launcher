; Per-user installer shared by every app that does not already have one. No admin rights needed.
; Values come from the command line (see build.ps1):
;   NAME     shown name, also the folder in %LOCALAPPDATA%\Programs       "Rare Launcher"
;   ID       key in Windows' list of installed apps                       "RareLauncher"
;   EXE      program to start                                             "RareLauncher.exe"
;   VERSION  X.Y.Z      SRC  folder to install      ICON  .ico file      OUTFILE  the Setup.exe to write
;   OWNUNINSTALL  optional: the program has its own uninstall window, opened with --uninstall
;   DATA     optional folder in %LOCALAPPDATA% removed by the uninstaller
; Options:  /S installs silently.  /RELAUNCH opens the app at the end of a silent install.
Unicode true
SetCompressor /SOLID lzma
RequestExecutionLevel user
ManifestDPIAware true

!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${ID}"
!define CLOSE_TRIES 60       ; x 500 ms: time left to the app to close by itself

Name "${NAME}"
OutFile "${OUTFILE}"
InstallDir "$LOCALAPPDATA\Programs\${NAME}"
BrandingText "${NAME} ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "${NAME}"
VIAddVersionKey /LANG=1033 "FileDescription" "${NAME} Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "${NAME}"

!include "MUI2.nsh"
!include "FileFunc.nsh"
!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Open ${NAME}"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Var Tries

; A running program cannot be opened for writing. Wait for it instead of closing it by force.
!macro WaitUntilClosed
  StrCpy $Tries 0
  ${Do}
    ${IfNot} ${FileExists} "$INSTDIR\${EXE}"
      ${ExitDo}
    ${EndIf}
    ClearErrors
    FileOpen $0 "$INSTDIR\${EXE}" a
    ${IfNot} ${Errors}
      FileClose $0
      ${ExitDo}
    ${EndIf}
    ${If} $Tries >= ${CLOSE_TRIES}
      MessageBox MB_OK|MB_ICONSTOP "${NAME} is still open. Close it and try again." /SD IDOK
      !insertmacro Relaunch
      SetErrorLevel 3
      Abort
    ${EndIf}
    IntOp $Tries $Tries + 1
    Sleep 500
  ${Loop}
!macroend

!macro Relaunch
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/RELAUNCH" $1
  ${IfNot} ${Errors}
    Exec '"$INSTDIR\${EXE}"'
  ${EndIf}
!macroend

Section "Install"
  !insertmacro WaitUntilClosed
  SetOutPath "$INSTDIR"
  ; Keep the previous program until the new one is in place.
  Delete "$INSTDIR\${EXE}.old"
  Rename "$INSTDIR\${EXE}" "$INSTDIR\${EXE}.old"
  ClearErrors
  File /r "${SRC}\*.*"
  ${If} ${Errors}
    ${If} ${FileExists} "$INSTDIR\${EXE}.old"
      Delete "$INSTDIR\${EXE}"
      Rename "$INSTDIR\${EXE}.old" "$INSTDIR\${EXE}"
    ${EndIf}
    !insertmacro Relaunch
    SetErrorLevel 2
    Abort
  ${EndIf}
  Delete "$INSTDIR\${EXE}.old"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  ; Only the first time: an update must not bring back a shortcut the user deleted.
  ReadRegStr $0 HKCU "${UNINSTKEY}" "DisplayVersion"
  ${If} $0 == ""
    CreateShortcut "$DESKTOP\${NAME}.lnk" "$INSTDIR\${EXE}"
    CreateShortcut "$SMPROGRAMS\${NAME}.lnk" "$INSTDIR\${EXE}"
  ${EndIf}
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${NAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${NAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
!ifdef OWNUNINSTALL
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\${EXE}" --uninstall'
!else
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
!endif
  WriteRegStr HKCU "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" $0
  !insertmacro Relaunch
SectionEnd

Section "Uninstall"
  !insertmacro WaitUntilClosed
  Delete "$DESKTOP\${NAME}.lnk"
  Delete "$SMPROGRAMS\${NAME}.lnk"
  ; An antivirus may still be reading a file: try again for a few seconds.
  ${ForEach} $Tries 1 20 + 1
    RMDir /r "$INSTDIR"
    ${IfNot} ${FileExists} "$INSTDIR\*.*"
      ${ExitFor}
    ${EndIf}
    Sleep 250
  ${Next}
!ifdef DATA
  RMDir /r "$LOCALAPPDATA\${DATA}"
!endif
  DeleteRegKey HKCU "${UNINSTKEY}"
SectionEnd
