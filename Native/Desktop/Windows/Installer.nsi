Unicode true
RequestExecutionLevel user
SetCompressor /SOLID lzma

!include MUI2.nsh
!include FileFunc.nsh
!include x64.nsh
!include WinVer.nsh
!include "${PAYLOAD_INCLUDE}"

!define PRODUCT "AvaAvaDance"
!define PUBLISHER "matsuvr"
!define REGKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PRODUCT}"
!define INSTALLROOT "$LOCALAPPDATA\Programs\${PRODUCT}"
!define SHORTCUT "$SMPROGRAMS\${PRODUCT}.lnk"

Name "${PRODUCT} ${PRODUCT_VERSION}"
OutFile "${SETUP_FILE}"
InstallDir "${INSTALLROOT}"
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey /LANG=1033 "ProductName" "${PRODUCT}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey /LANG=1033 "FileVersion" "${FILE_VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "${PRODUCT} Windows x64 Setup"
VIAddVersionKey /LANG=1033 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) matsuvr and AvaAvaDance contributors"

!define MUI_ABORTWARNING
!define MUI_ICON "..\..\..\Icons\AvaAvaDance.ico"
!define MUI_UNICON "..\..\..\Icons\AvaAvaDance.ico"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Japanese"

LangString WrongPlatform ${LANG_ENGLISH} "AvaAvaDance requires Windows 10 or later on an x64 PC."
LangString WrongPlatform ${LANG_JAPANESE} "AvaAvaDance には x64 版の Windows 10 以降が必要です。"
LangString Busy ${LANG_ENGLISH} "Close AvaAvaDance and any other AvaAvaDance setup or uninstaller, then try again."
LangString Busy ${LANG_JAPANESE} "AvaAvaDance と、ほかのセットアップやアンインストーラーを閉じてから、もう一度実行してください。"
LangString InstallFailed ${LANG_ENGLISH} "Setup could not complete. Check available disk space and access to the installation folder, then try again."
LangString InstallFailed ${LANG_JAPANESE} "インストールを完了できませんでした。空き容量とインストール先へのアクセス権を確認し、もう一度実行してください。"
LangString RemoveFailed ${LANG_ENGLISH} "Uninstall could not complete. Check access to the installation folder."
LangString RemoveFailed ${LANG_JAPANESE} "アンインストールを完了できませんでした。インストール先へのアクセス権を確認してください。"
LangString FilesKept ${LANG_ENGLISH} "Files remain in $Retired."
LangString FilesKept ${LANG_JAPANESE} "$Retired にファイルが残っています。"

Var AppDir
Var Stage
Var Retired
Var Upgrading

!macro SetupContext
  SetShellVarContext current
  SetRegView 64
  StrCpy $AppDir "${INSTALLROOT}\app"
!macroend

!macro LockSetup busy
  ; Keep the lock open until process exit. The file belongs to this Windows user.
  System::Call 'kernel32::CreateFileW(w "$LOCALAPPDATA\matsuvr.AvaAvaDance.Setup.lock", i 0x40010000, i 0, p 0, i 4, i 0x04000100, p 0) p.r0'
  IntCmp $0 -1 ${busy}
!macroend

!macro CheckDirectory directory failed
  ; Accept a missing path or a plain directory. Avoid following junctions.
  System::Call 'kernel32::GetFileAttributesW(w "${directory}") i.r0'
  ${If} $0 != -1
    IntOp $0 $0 & 0x410
    IntCmp $0 0x10 +2
    Goto ${failed}
  ${EndIf}
!macroend

!macro CheckClosed directory busy
  ${If} ${FileExists} "${directory}\${PRODUCT}.exe"
    System::Call 'kernel32::CreateFileW(w "${directory}\${PRODUCT}.exe", i 0x40000000, i 0, p 0, i 3, i 0, p 0) p.r0'
    IntCmp $0 -1 ${busy}
    System::Call 'kernel32::CloseHandle(p r0)'
  ${EndIf}
!macroend

Function .onInit
  !insertmacro SetupContext
  StrCpy $INSTDIR "${INSTALLROOT}"
  ${IfNot} ${IsNativeAMD64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "$(WrongPlatform)" /SD IDOK
    Abort
  ${EndIf}
  !insertmacro LockSetup busy
  Return
busy:
  MessageBox MB_ICONEXCLAMATION "$(Busy)" /SD IDOK
  Abort
FunctionEnd

Section "Install"
  !insertmacro CheckDirectory "$LOCALAPPDATA\Programs" failed
  !insertmacro CheckDirectory "$INSTDIR" failed
  !insertmacro CheckDirectory "$AppDir" failed
  ReadRegStr $1 HKCU "${REGKEY}" InstallLocation
  ${If} $1 == "$AppDir"
    IfFileExists "$AppDir\Uninstall.exe" 0 failed
    !insertmacro CheckClosed "$AppDir" busy
    StrCpy $Upgrading 1
  ${Else}
    IfFileExists "$AppDir\*.*" failed
    IfFileExists "${SHORTCUT}" failed
    StrCmp $1 "" +2
    Goto failed
  ${EndIf}

  ClearErrors
  CreateDirectory "$INSTDIR"
  GetTempFileName $Stage "$INSTDIR"
  IfErrors failed
  Delete "$Stage"
  IfErrors failed
  !insertmacro ExtractPayload "$Stage" failed
  WriteUninstaller "$Stage\Uninstall.exe"
  IfErrors failed
  SetOutPath "$TEMP"

  ${If} $Upgrading == 1
    !insertmacro CheckClosed "$AppDir" busy
    GetTempFileName $Retired "$INSTDIR"
    IfErrors failed
    Delete "$Retired"
    IfErrors failed
    StrCpy $Retired "$Retired.previous"
    Rename "$AppDir" "$Retired"
    IfErrors busy
  ${EndIf}
  Rename "$Stage" "$AppDir"
  IfErrors restoreOld

  ${If} $Upgrading != 1
    SetOutPath "$AppDir"
    CreateShortcut "${SHORTCUT}" "$AppDir\${PRODUCT}.exe"
    IfErrors registrationFailed
    WriteRegStr HKCU "${REGKEY}" InstallLocation "$AppDir"
    WriteRegStr HKCU "${REGKEY}" DisplayName "${PRODUCT}"
    WriteRegStr HKCU "${REGKEY}" DisplayIcon '$\"$AppDir\${PRODUCT}.exe$\",0'
    WriteRegStr HKCU "${REGKEY}" Publisher "${PUBLISHER}"
    WriteRegStr HKCU "${REGKEY}" UninstallString '$\"$AppDir\Uninstall.exe$\"'
    WriteRegDWORD HKCU "${REGKEY}" NoModify 1
    WriteRegDWORD HKCU "${REGKEY}" NoRepair 1
  ${EndIf}
  WriteRegStr HKCU "${REGKEY}" DisplayVersion "${PRODUCT_VERSION}"
  IfErrors registrationFailed

  ${If} $Upgrading == 1
    ; The previous uninstaller has the file list for that build.
    ExecWait '$\"$Retired\Uninstall.exe$\" /S /RETIRED _?=$Retired' $0
    ${IfNot} ${Errors}
    ${AndIf} $0 == 0
      Delete "$Retired\Uninstall.exe"
      RMDir "$Retired"
    ${EndIf}
    IfFileExists "$Retired\*.*" 0 +2
    MessageBox MB_ICONINFORMATION "$(FilesKept)" /SD IDOK
  ${EndIf}
  Goto done

registrationFailed:
  SetOutPath "$TEMP"
  ${If} $Upgrading != 1
    Delete "${SHORTCUT}"
    DeleteRegKey HKCU "${REGKEY}"
  ${EndIf}
  Rename "$AppDir" "$Stage"
restoreOld:
  ${If} $Upgrading == 1
    Rename "$Retired" "$AppDir"
  ${EndIf}
failed:
  MessageBox MB_ICONSTOP "$(InstallFailed)" /SD IDOK
  Goto abortInstall
busy:
  MessageBox MB_ICONEXCLAMATION "$(Busy)" /SD IDOK
abortInstall:
  SetOutPath "$TEMP"
  ${If} $Stage != ""
    !insertmacro DeletePayload "$Stage"
    Delete "$Stage\Uninstall.exe"
    RMDir "$Stage"
    Delete "$Stage"
  ${EndIf}
  Abort
done:
SectionEnd

Function un.onInit
  !insertmacro SetupContext
  !insertmacro CheckDirectory "$LOCALAPPDATA\Programs" failed
  !insertmacro CheckDirectory "${INSTALLROOT}" failed
  !insertmacro CheckDirectory "$INSTDIR" failed
  ${GetParameters} $1
  ${GetOptions} $1 "/RETIRED" $2
  ${IfNot} ${Errors}
    ${GetParent} "$INSTDIR" $1
    StrCpy $2 "$INSTDIR" 9 -9
    StrCmp $1 "${INSTALLROOT}" 0 failed
    StrCmp $2 ".previous" 0 failed
    StrCmp $EXEDIR "$INSTDIR" 0 failed
    StrCpy $Retired "$INSTDIR"
    Return
  ${EndIf}
  !insertmacro LockSetup busy
  ReadRegStr $1 HKCU "${REGKEY}" InstallLocation
  StrCmp $INSTDIR "$AppDir" 0 failed
  StrCmp $1 "$AppDir" 0 failed
  Return
busy:
  MessageBox MB_ICONEXCLAMATION "$(Busy)" /SD IDOK
  Abort
failed:
  MessageBox MB_ICONSTOP "$(RemoveFailed)" /SD IDOK
  Abort
FunctionEnd

Section "Uninstall"
  !insertmacro CheckPayloadDirs "$INSTDIR" failed
  ${If} $Retired != ""
    !insertmacro DeletePayload "$Retired"
    Goto done
  ${EndIf}

  !insertmacro CheckClosed "$AppDir" busy
  SetOutPath "$TEMP"
  ClearErrors
  GetTempFileName $Retired "${INSTALLROOT}"
  IfErrors failed
  Delete "$Retired"
  IfErrors failed
  StrCpy $Retired "$Retired.previous"
  Rename "$AppDir" "$Retired"
  IfErrors busy
  DeleteRegKey HKCU "${REGKEY}"
  ${If} ${Errors}
    Rename "$Retired" "$AppDir"
    Goto failed
  ${EndIf}
  Delete "${SHORTCUT}"
  !insertmacro DeletePayload "$Retired"
  Delete "$Retired\Uninstall.exe"
  RMDir "$Retired"
  IfFileExists "$Retired\*.*" 0 +2
  MessageBox MB_ICONINFORMATION "$(FilesKept)" /SD IDOK
  RMDir "${INSTALLROOT}"
  Goto done
busy:
  MessageBox MB_ICONEXCLAMATION "$(Busy)" /SD IDOK
  Abort
failed:
  MessageBox MB_ICONSTOP "$(RemoveFailed)" /SD IDOK
  Abort
done:
SectionEnd
