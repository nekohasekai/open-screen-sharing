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

LangString ARCHITECTURE_MISMATCH ${LANG_ENGLISH} "This installer is for ${ARCH} PCs. Download the installer that matches this PC’s processor."
LangString ARCHITECTURE_MISMATCH ${LANG_SIMPCHINESE} "此安装程序适用于 ${ARCH} PC。请下载与此 PC 处理器匹配的安装程序。"
LangString ARCHITECTURE_MISMATCH ${LANG_TRADCHINESE} "此安裝程式適用於 ${ARCH} PC。請下載與此 PC 處理器相符的安裝程式。"
LangString ARCHITECTURE_MISMATCH ${LANG_JAPANESE} "このインストーラは${ARCH} PC用です。このPCのプロセッサに対応したインストーラをダウンロードしてください。"
LangString ARCHITECTURE_MISMATCH ${LANG_KOREAN} "이 설치 프로그램은 ${ARCH} PC용입니다. 이 PC의 프로세서에 맞는 설치 프로그램을 다운로드하십시오."
LangString ARCHITECTURE_MISMATCH ${LANG_GERMAN} "Dieses Installationsprogramm ist für ${ARCH}-PCs. Lade das Installationsprogramm herunter, das zum Prozessor dieses PCs passt."
LangString ARCHITECTURE_MISMATCH ${LANG_FRENCH} "Ce programme d’installation est destiné aux PC ${ARCH}. Téléchargez le programme d’installation correspondant au processeur de ce PC."
LangString ARCHITECTURE_MISMATCH ${LANG_SPANISH} "Este instalador es para PC ${ARCH}. Descarga el instalador que corresponda al procesador de este PC."
LangString ARCHITECTURE_MISMATCH ${LANG_SPANISHINTERNATIONAL} "Este instalador es para PC ${ARCH}. Descarga el instalador que corresponda al procesador de esta PC."
LangString ARCHITECTURE_MISMATCH ${LANG_ITALIAN} "Questo programma di installazione è per PC ${ARCH}. Scarica il programma di installazione adatto al processore di questo PC."
LangString ARCHITECTURE_MISMATCH ${LANG_PORTUGUESEBR} "Este instalador é para PCs ${ARCH}. Baixe o instalador compatível com o processador deste PC."
LangString ARCHITECTURE_MISMATCH ${LANG_PORTUGUESE} "Este instalador destina-se a PC ${ARCH}. Descarregue o instalador compatível com o processador deste PC."
LangString ARCHITECTURE_MISMATCH ${LANG_RUSSIAN} "Этот установщик предназначен для ПК ${ARCH}. Загрузите установщик, соответствующий процессору этого ПК."
LangString ARCHITECTURE_MISMATCH ${LANG_UKRAINIAN} "Цей інсталятор призначено для ПК ${ARCH}. Завантажте інсталятор, що відповідає процесору цього ПК."
LangString ARCHITECTURE_MISMATCH ${LANG_DUTCH} "Dit installatieprogramma is bedoeld voor ${ARCH}-pc’s. Download het installatieprogramma dat past bij de processor van deze pc."
LangString ARCHITECTURE_MISMATCH ${LANG_POLISH} "Ten instalator jest przeznaczony dla komputerów PC ${ARCH}. Pobierz instalator zgodny z procesorem tego komputera."
LangString ARCHITECTURE_MISMATCH ${LANG_CZECH} "Tento instalátor je určen pro počítače ${ARCH}. Stáhněte si instalátor odpovídající procesoru tohoto počítače."
LangString ARCHITECTURE_MISMATCH ${LANG_SLOVAK} "Tento inštalátor je určený pre počítače ${ARCH}. Stiahnite si inštalátor zodpovedajúci procesoru tohto počítača."
LangString ARCHITECTURE_MISMATCH ${LANG_SLOVENIAN} "Ta namestitveni program je namenjen računalnikom ${ARCH}. Prenesite namestitveni program, ki ustreza procesorju tega računalnika."
LangString ARCHITECTURE_MISMATCH ${LANG_SWEDISH} "Det här installationsprogrammet är för ${ARCH}-datorer. Hämta det installationsprogram som passar den här datorns processor."
LangString ARCHITECTURE_MISMATCH ${LANG_DANISH} "Dette installationsprogram er til ${ARCH}-pc’er. Download det installationsprogram, der passer til processoren i denne pc."
LangString ARCHITECTURE_MISMATCH ${LANG_NORWEGIAN} "Dette installeringsprogrammet er for ${ARCH}-PC-er. Last ned installeringsprogrammet som passer til prosessoren i denne PC-en."
LangString ARCHITECTURE_MISMATCH ${LANG_ARABIC} "برنامج التثبيت هذا مخصص لأجهزة الكمبيوتر بمعالج ${ARCH}. نزّل برنامج التثبيت المتوافق مع معالج هذا الكمبيوتر."
LangString ARCHITECTURE_MISMATCH ${LANG_HEBREW} "מתקין זה מיועד למחשבי ${ARCH}. יש להוריד את המתקין המתאים למעבד של מחשב זה."
LangString ARCHITECTURE_MISMATCH ${LANG_VIETNAMESE} "Trình cài đặt này dành cho PC ${ARCH}. Hãy tải về trình cài đặt phù hợp với bộ xử lý của PC này."
LangString ARCHITECTURE_MISMATCH ${LANG_INDONESIAN} "Penginstal ini untuk PC ${ARCH}. Unduh penginstal yang sesuai dengan prosesor PC ini."

LangString RDP_FILE_DESCRIPTION ${LANG_ENGLISH} "Remote Desktop Connection File"
LangString RDP_FILE_DESCRIPTION ${LANG_SIMPCHINESE} "远程桌面连接文件"
LangString RDP_FILE_DESCRIPTION ${LANG_TRADCHINESE} "遠端桌面連線檔案"
LangString RDP_FILE_DESCRIPTION ${LANG_JAPANESE} "リモート デスクトップ接続ファイル"
LangString RDP_FILE_DESCRIPTION ${LANG_KOREAN} "원격 데스크톱 연결 파일"
LangString RDP_FILE_DESCRIPTION ${LANG_GERMAN} "Datei für Remotedesktopverbindung"
LangString RDP_FILE_DESCRIPTION ${LANG_FRENCH} "Fichier de connexion Bureau à distance"
LangString RDP_FILE_DESCRIPTION ${LANG_SPANISH} "Archivo de Conexión a Escritorio remoto"
LangString RDP_FILE_DESCRIPTION ${LANG_SPANISHINTERNATIONAL} "Archivo de Conexión a Escritorio remoto"
LangString RDP_FILE_DESCRIPTION ${LANG_ITALIAN} "File di Connessione Desktop remoto"
LangString RDP_FILE_DESCRIPTION ${LANG_PORTUGUESEBR} "Arquivo de Conexão de Área de Trabalho Remota"
LangString RDP_FILE_DESCRIPTION ${LANG_PORTUGUESE} "Ficheiro de Ligação ao Ambiente de Trabalho Remoto"
LangString RDP_FILE_DESCRIPTION ${LANG_RUSSIAN} "Файл подключения к удаленному рабочему столу"
LangString RDP_FILE_DESCRIPTION ${LANG_UKRAINIAN} "Файл підключення до віддаленого робочого стола"
LangString RDP_FILE_DESCRIPTION ${LANG_DUTCH} "Bestand voor verbinding met extern bureaublad"
LangString RDP_FILE_DESCRIPTION ${LANG_POLISH} "Plik połączenia pulpitu zdalnego"
LangString RDP_FILE_DESCRIPTION ${LANG_CZECH} "Soubor připojení ke vzdálené ploše"
LangString RDP_FILE_DESCRIPTION ${LANG_SLOVAK} "Súbor pripojenia k vzdialenej ploche"
LangString RDP_FILE_DESCRIPTION ${LANG_SLOVENIAN} "Datoteka povezave z oddaljenim namizjem"
LangString RDP_FILE_DESCRIPTION ${LANG_SWEDISH} "Fil för anslutning till fjärrskrivbord"
LangString RDP_FILE_DESCRIPTION ${LANG_DANISH} "Fil til fjernskrivebordsforbindelse"
LangString RDP_FILE_DESCRIPTION ${LANG_NORWEGIAN} "Fil for tilkobling til eksternt skrivebord"
LangString RDP_FILE_DESCRIPTION ${LANG_ARABIC} "ملف الاتصال بسطح المكتب البعيد"
LangString RDP_FILE_DESCRIPTION ${LANG_HEBREW} "קובץ חיבור לשולחן עבודה מרוחק"
LangString RDP_FILE_DESCRIPTION ${LANG_VIETNAMESE} "Tệp Kết nối Máy tính Từ xa"
LangString RDP_FILE_DESCRIPTION ${LANG_INDONESIAN} "File Koneksi Desktop Jarak Jauh"

LangString APP_DESCRIPTION ${LANG_ENGLISH} "Connect to Macs and PCs with VNC and RDP."
LangString APP_DESCRIPTION ${LANG_SIMPCHINESE} "使用 VNC 和 RDP 连接到 Mac 和 PC。"
LangString APP_DESCRIPTION ${LANG_TRADCHINESE} "使用 VNC 和 RDP 連線至 Mac 和 PC。"
LangString APP_DESCRIPTION ${LANG_JAPANESE} "VNCとRDPでMacやPCに接続します。"
LangString APP_DESCRIPTION ${LANG_KOREAN} "VNC 및 RDP를 사용하여 Mac 및 PC에 연결합니다."
LangString APP_DESCRIPTION ${LANG_GERMAN} "Mit VNC und RDP eine Verbindung zu Macs und PCs herstellen."
LangString APP_DESCRIPTION ${LANG_FRENCH} "Connectez-vous à des Mac et des PC avec VNC et RDP."
LangString APP_DESCRIPTION ${LANG_SPANISH} "Conéctate a Mac y PC con VNC y RDP."
LangString APP_DESCRIPTION ${LANG_SPANISHINTERNATIONAL} "Conéctate a Mac y PC con VNC y RDP."
LangString APP_DESCRIPTION ${LANG_ITALIAN} "Connettiti a Mac e PC con VNC e RDP."
LangString APP_DESCRIPTION ${LANG_PORTUGUESEBR} "Conecte-se a Macs e PCs com VNC e RDP."
LangString APP_DESCRIPTION ${LANG_PORTUGUESE} "Ligue-se a Macs e PC com VNC e RDP."
LangString APP_DESCRIPTION ${LANG_RUSSIAN} "Подключайтесь к компьютерам Mac и ПК по VNC и RDP."
LangString APP_DESCRIPTION ${LANG_UKRAINIAN} "Підключайтеся до комп’ютерів Mac і ПК через VNC і RDP."
LangString APP_DESCRIPTION ${LANG_DUTCH} "Maak verbinding met Macs en pc’s via VNC en RDP."
LangString APP_DESCRIPTION ${LANG_POLISH} "Łącz się z komputerami Mac i PC przez VNC i RDP."
LangString APP_DESCRIPTION ${LANG_CZECH} "Připojujte se k Macům a PC přes VNC a RDP."
LangString APP_DESCRIPTION ${LANG_SLOVAK} "Pripájajte sa k Macom a PC cez VNC a RDP."
LangString APP_DESCRIPTION ${LANG_SLOVENIAN} "Povežite se z računalniki Mac in PC prek VNC in RDP."
LangString APP_DESCRIPTION ${LANG_SWEDISH} "Anslut till Mac- och pc-datorer med VNC och RDP."
LangString APP_DESCRIPTION ${LANG_DANISH} "Opret forbindelse til Mac- og pc-computere med VNC og RDP."
LangString APP_DESCRIPTION ${LANG_NORWEGIAN} "Koble til Mac-er og PC-er med VNC og RDP."
LangString APP_DESCRIPTION ${LANG_ARABIC} "اتصل بأجهزة Mac والكمبيوتر الشخصي عبر VNC وRDP."
LangString APP_DESCRIPTION ${LANG_HEBREW} "התחברות למחשבי Mac ו‑PC באמצעות VNC ו‑RDP."
LangString APP_DESCRIPTION ${LANG_VIETNAMESE} "Kết nối với máy Mac và PC bằng VNC và RDP."
LangString APP_DESCRIPTION ${LANG_INDONESIAN} "Hubungkan ke Mac dan PC dengan VNC dan RDP."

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
    MessageBox MB_ICONSTOP "$(ARCHITECTURE_MISMATCH)" /SD IDOK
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
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile" "" "$(RDP_FILE_DESCRIPTION)"
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile\DefaultIcon" "" '"$INSTDIR\${APP_EXE}",0'
  WriteRegStr SHCTX "Software\Classes\${APP_ID}.RdpFile\shell\open\command" "" '${OPEN_COMMAND}'
  WriteRegStr SHCTX "Software\Classes\.rdp\OpenWithProgids" "${APP_ID}.RdpFile" ""
  WriteRegStr SHCTX "Software\Classes\Applications\${APP_EXE}" "FriendlyAppName" "${APP_NAME}"
  WriteRegStr SHCTX "Software\Classes\Applications\${APP_EXE}\SupportedTypes" ".rdp" ""
  WriteRegStr SHCTX "${CAPABILITIES_KEY}\FileAssociations" ".rdp" "${APP_ID}.RdpFile"
  WriteRegStr SHCTX "${CAPABILITIES_KEY}" "ApplicationName" "${APP_NAME}"
  WriteRegStr SHCTX "${CAPABILITIES_KEY}" "ApplicationDescription" "$(APP_DESCRIPTION)"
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
