Unicode true
ManifestDPIAware true
ManifestSupportedOS Win10
SetCompressor /SOLID lzma
SetCompressorDictSize 64
SetDateSave off
SetFont "Segoe UI" 9

!ifndef VERSION | BUILD_NUMBER | ARCH | SOURCE_DIR | OUTPUT
  !error "VERSION, BUILD_NUMBER, ARCH, SOURCE_DIR and OUTPUT must be defined"
!endif

!define APP_NAME "Open Screen Sharing"
!define APP_ID "OpenScreenSharing"
!define APP_EXE "OpenScreenSharing.exe"
!define APP_USER_MODEL_ID "Io.Nekohasekai.ScreenSharing"
!define APP_PUBLISHER "nekohasekai"
!define APP_URL "https://github.com/nekohasekai/open-screen-sharing"
!define APP_KEY "Software\${APP_ID}"
!define CAPABILITIES_KEY "${APP_KEY}\Capabilities"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_ID}"
!define APP_PATHS_KEY "Software\Microsoft\Windows\CurrentVersion\App Paths\${APP_EXE}"
!define OPEN_COMMAND '"$INSTDIR\${APP_EXE}" "%1"'
!define INSTALL_MANIFEST_NAME "install.manifest"

!define MULTIUSER_EXECUTIONLEVEL Highest
!define MULTIUSER_MUI
!define MULTIUSER_INSTALLMODE_COMMANDLINE
!define MULTIUSER_USE_PROGRAMFILES64
!define MULTIUSER_INSTALLMODE_INSTDIR "${APP_ID}"
!define MULTIUSER_INSTALLMODE_DEFAULT_REGISTRY_KEY "${APP_KEY}"
!define MULTIUSER_INSTALLMODE_DEFAULT_REGISTRY_VALUENAME "InstallLocation"
!define MULTIUSER_INSTALLMODE_INSTDIR_REGISTRY_KEY "${APP_KEY}"
!define MULTIUSER_INSTALLMODE_INSTDIR_REGISTRY_VALUENAME "InstallLocation"

!include MultiUser.nsh
!include MUI2.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include x64.nsh

!if "${ARCH}" == "x64"
  !define PAYLOAD_MACHINE 34404
!else if "${ARCH}" == "arm64"
  !define PAYLOAD_MACHINE 43620
!else
  !error "unsupported architecture ${ARCH}"
!endif

!tempfile INSTALL_MANIFEST
!system `powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$ErrorActionPreference = 'Stop'; $root = (Resolve-Path -LiteralPath '${SOURCE_DIR}').Path.TrimEnd('\') + '\'; $files = @(Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object { $_.FullName.Substring($root.Length) } | Sort-Object); $directories = @(Get-ChildItem -LiteralPath $root -Recurse -Directory | ForEach-Object { $_.FullName.Substring($root.Length) + '\' } | Sort-Object -Property Length -Descending); [IO.File]::WriteAllLines('${INSTALL_MANIFEST}', [string[]]($files + $directories))"` = 0

!searchparse /noerrors "${VERSION}.0.0" "" VERSION_MAJOR "." VERSION_MINOR "." VERSION_PATCH "."

Name "${APP_NAME}"
OutFile "${OUTPUT}"
BrandingText " "

!define MUI_ICON "..\Assets\AppIcon.ico"
!define MUI_UNICON "..\Assets\AppIcon.ico"
!define MUI_ABORTWARNING

!insertmacro MULTIUSER_PAGE_INSTALLMODE
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchApplication
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "TradChinese"
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "Korean"
!insertmacro MUI_LANGUAGE "German"
!insertmacro MUI_LANGUAGE "French"
!insertmacro MUI_LANGUAGE "Spanish"
!insertmacro MUI_LANGUAGE "SpanishInternational"
!insertmacro MUI_LANGUAGE "Italian"
!insertmacro MUI_LANGUAGE "PortugueseBR"
!insertmacro MUI_LANGUAGE "Portuguese"
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "Ukrainian"
!insertmacro MUI_LANGUAGE "Dutch"
!insertmacro MUI_LANGUAGE "Polish"
!insertmacro MUI_LANGUAGE "Czech"
!insertmacro MUI_LANGUAGE "Slovak"
!insertmacro MUI_LANGUAGE "Slovenian"
!insertmacro MUI_LANGUAGE "Swedish"
!insertmacro MUI_LANGUAGE "Danish"
!insertmacro MUI_LANGUAGE "Norwegian"
!insertmacro MUI_LANGUAGE "Arabic"
!insertmacro MUI_LANGUAGE "Hebrew"
!insertmacro MUI_LANGUAGE "Vietnamese"
!insertmacro MUI_LANGUAGE "Indonesian"

VIProductVersion "${VERSION_MAJOR}.${VERSION_MINOR}.${VERSION_PATCH}.${BUILD_NUMBER}"
VIFileVersion "${VERSION_MAJOR}.${VERSION_MINOR}.${VERSION_PATCH}.${BUILD_NUMBER}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileVersion" "${VERSION}.${BUILD_NUMBER}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileDescription" "${APP_NAME} Setup"
VIAddVersionKey /LANG=${LANG_ENGLISH} "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "LegalCopyright" "${APP_PUBLISHER}"

!macro WaitForApplication
  StrCpy $R0 0
  ${DoWhile} ${FileExists} "$INSTDIR\${APP_EXE}"
    ClearErrors
    FileOpen $R1 "$INSTDIR\${APP_EXE}" a
    ${IfNot} ${Errors}
      FileClose $R1
      ${Break}
    ${EndIf}
    IntOp $R0 $R0 + 1
    ${If} $R0 >= 20
      ${Break}
    ${EndIf}
    Sleep 500
  ${Loop}
!macroend

!macro RegisterUrlScheme SCHEME DESCRIPTION
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.Url.${SCHEME}" "" "URL:${DESCRIPTION}"
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.Url.${SCHEME}" "URL Protocol" ""
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.Url.${SCHEME}\DefaultIcon" "" '"$INSTDIR\${APP_EXE}",0'
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.Url.${SCHEME}\shell\open\command" "" '${OPEN_COMMAND}'
  WriteRegStr SHCTX "${CAPABILITIES_KEY}\URLAssociations" "${SCHEME}" "${APP_ID}.Url.${SCHEME}"
  ClearErrors
  ReadRegStr $0 HKCR "${SCHEME}" "URL Protocol"
  ${If} ${Errors}
    WriteRegStr SHCTX "Software\Classes\${SCHEME}" "" "URL:${DESCRIPTION}"
    WriteRegStr SHCTX "Software\Classes\${SCHEME}" "URL Protocol" ""
    WriteRegStr SHCTX "Software\Classes\${SCHEME}\DefaultIcon" "" '"$INSTDIR\${APP_EXE}",0'
    WriteRegStr SHCTX "Software\Classes\${SCHEME}\shell\open\command" "" '${OPEN_COMMAND}'
  ${EndIf}
!macroend

!macro DefineRemoveInstalledFiles PREFIX
  Function ${PREFIX}RemoveInstalledFiles
    Push $0
    Push $1
    Push $2
    ClearErrors
    FileOpen $0 "$INSTDIR\${INSTALL_MANIFEST_NAME}" r
    ${IfNot} ${Errors}
      ${Do}
        ClearErrors
        FileRead $0 $1
        ${If} ${Errors}
          ${Break}
        ${EndIf}
        ${Do}
          StrCpy $2 $1 1 -1
          ${If} $2 == "$\r"
          ${OrIf} $2 == "$\n"
            StrCpy $1 $1 -1
          ${Else}
            ${Break}
          ${EndIf}
        ${Loop}
        StrCpy $2 $1 1 -1
        ${If} $1 == ""
          ${Continue}
        ${ElseIf} $2 == "\"
          StrCpy $1 $1 -1
          RMDir "$INSTDIR\$1"
        ${Else}
          Delete "$INSTDIR\$1"
        ${EndIf}
      ${Loop}
      FileClose $0
      Delete "$INSTDIR\${INSTALL_MANIFEST_NAME}"
    ${EndIf}
    Pop $2
    Pop $1
    Pop $0
  FunctionEnd
!macroend

!insertmacro DefineRemoveInstalledFiles ""
!insertmacro DefineRemoveInstalledFiles "un."

!macro UnregisterUrlScheme SCHEME
  DeleteRegKey SHCTX "Software\Classes\${APP_ID}.Url.${SCHEME}"
  ReadRegStr $0 SHCTX "Software\Classes\${SCHEME}\shell\open\command" ""
  ${If} $0 == '${OPEN_COMMAND}'
    DeleteRegKey SHCTX "Software\Classes\${SCHEME}"
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${IsNativeMachineArchitecture} ${PAYLOAD_MACHINE}
    MessageBox MB_ICONSTOP "This installer is for ${ARCH} PCs. Download the installer that matches this PC's processor." /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  !insertmacro MULTIUSER_INIT
FunctionEnd

Function un.onInit
  SetRegView 64
  !insertmacro MULTIUSER_UNINIT
FunctionEnd

Function LaunchApplication
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${APP_EXE}"'
FunctionEnd

Function SetShortcutAppUserModelID
  Exch $0
  Push $1
  Push $2
  Push $3
  Push $4
  Push $5
  Push $9
  System::Call 'ole32::CoCreateInstance(g "{00021401-0000-0000-C000-000000000046}", p 0, i 1, g "{000214F9-0000-0000-C000-000000000046}", *p .r1) i .r9'
  ${If} $9 = 0
    System::Call '$1->0(g "{0000010B-0000-0000-C000-000000000046}", *p .r2) i .r9'
    ${If} $9 = 0
      System::Call '$2->5(w r0, i 2) i .r9'
      ${If} $9 = 0
        System::Call '$1->0(g "{886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99}", *p .r3) i .r9'
        ${If} $9 = 0
          System::Call '*(g "{9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}", i 5) p .r4'
          System::Call '*(&i2 31, &i2 0, &i2 0, &i2 0, w "${APP_USER_MODEL_ID}", p 0) p .r5'
          System::Call '$3->6(p r4, p r5) i .r9'
          ${If} $9 = 0
            System::Call '$3->7() i .r9'
          ${EndIf}
          System::Free $4
          System::Free $5
          System::Call '$3->2()'
          ${If} $9 = 0
            System::Call '$2->6(p 0, i 1)'
          ${EndIf}
        ${EndIf}
      ${EndIf}
      System::Call '$2->2()'
    ${EndIf}
    System::Call '$1->2()'
  ${EndIf}
  Pop $9
  Pop $5
  Pop $4
  Pop $3
  Pop $2
  Pop $1
  Pop $0
FunctionEnd

Section
  !insertmacro WaitForApplication
  Call RemoveInstalledFiles
  SetOutPath "$INSTDIR"
  File /r "${SOURCE_DIR}\*.*"
  File "/oname=${INSTALL_MANIFEST_NAME}" "${INSTALL_MANIFEST}"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateShortcut "$SMPROGRAMS\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}"
  Push "$SMPROGRAMS\${APP_NAME}.lnk"
  Call SetShortcutAppUserModelID

  WriteRegStr SHCTX "${APP_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr SHCTX "${APP_PATHS_KEY}" "" "$INSTDIR\${APP_EXE}"

  !insertmacro RegisterUrlScheme vnc VNC
  !insertmacro RegisterUrlScheme rdp RDP
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile" "" "Remote Desktop Connection File"
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile\DefaultIcon" "" '"$INSTDIR\${APP_EXE}",0'
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile\shell\open\command" "" '${OPEN_COMMAND}'
  WriteRegStr SHCTX "Software\Classes\.rdp\OpenWithProgids" "${APP_ID}.RdpFile" ""
  WriteRegStr SHCTX "Software\Classes\Applications\${APP_EXE}" "FriendlyAppName" "${APP_NAME}"
  WriteRegStr SHCTX "Software\Classes\Applications\${APP_EXE}\SupportedTypes" ".rdp" ""
  WriteRegStr SHCTX "${CAPABILITIES_KEY}\FileAssociations" ".rdp" "${APP_ID}.RdpFile"
  WriteRegStr SHCTX "${CAPABILITIES_KEY}" "ApplicationName" "${APP_NAME}"
  WriteRegStr SHCTX "${CAPABILITIES_KEY}" "ApplicationDescription" "Connect to Macs and PCs with VNC and RDP."
  WriteRegStr SHCTX "${CAPABILITIES_KEY}" "ApplicationIcon" '"$INSTDIR\${APP_EXE}",0'
  WriteRegStr SHCTX "Software\RegisteredApplications" "${APP_NAME}" "${CAPABILITIES_KEY}"

  WriteRegStr SHCTX "${UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "DisplayIcon" '"$INSTDIR\${APP_EXE}",0'
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "URLInfoAbout" "${APP_URL}"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe" /$MultiUser.InstallMode'
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /$MultiUser.InstallMode /S'
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "EstimatedSize" $0

  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  ${If} ${Silent}
    ${GetParameters} $0
    ClearErrors
    ${GetOptions} $0 "/Relaunch" $1
    ${IfNot} ${Errors}
      Call LaunchApplication
    ${EndIf}
  ${EndIf}
SectionEnd

Section Uninstall
  !insertmacro WaitForApplication
  Delete "$SMPROGRAMS\${APP_NAME}.lnk"

  !insertmacro UnregisterUrlScheme vnc
  !insertmacro UnregisterUrlScheme rdp
  DeleteRegKey SHCTX "Software\Classes\${APP_ID}.RdpFile"
  DeleteRegValue SHCTX "Software\Classes\.rdp\OpenWithProgids" "${APP_ID}.RdpFile"
  DeleteRegKey SHCTX "Software\Classes\Applications\${APP_EXE}"
  DeleteRegValue SHCTX "Software\RegisteredApplications" "${APP_NAME}"
  DeleteRegKey SHCTX "${APP_KEY}"
  DeleteRegKey SHCTX "${APP_PATHS_KEY}"
  DeleteRegKey SHCTX "${UNINSTALL_KEY}"

  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  Call un.RemoveInstalledFiles
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd

!delfile "${INSTALL_MANIFEST}"
