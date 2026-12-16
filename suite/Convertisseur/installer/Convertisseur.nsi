; Convertisseur - installateur
; Développé by alex.b
Unicode true
!include "MUI2.nsh"
!include "x64.nsh"

!define APPNAME   "Convertisseur"
!define EXENAME   "Convertisseur.exe"
!define VERSION   "1.1.1"
!define PUBLISHER "alex.b"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Convertisseur"

Name "${APPNAME} ${VERSION}"
OutFile "..\dist\Convertisseur-Setup-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\Convertisseur"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "${APPNAME} ${VERSION} - by ${PUBLISHER}"

VIProductVersion "1.1.1.0"
VIAddVersionKey /LANG=1036 "ProductName" "${APPNAME}"
VIAddVersionKey /LANG=1036 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=1036 "FileDescription" "Installateur ${APPNAME}"
VIAddVersionKey /LANG=1036 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1036 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1036 "LegalCopyright" "by ${PUBLISHER} - 2026"

!define MUI_ICON   "..\build\app.ico"
!define MUI_UNICON "..\build\app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Convertisseur de fichiers : audio, vidéo, images, PDF et documents Office, amélioration des photos par IA (4K / 1080p). Glisser-déposer, conversion par lots, 100 % en local (aucun envoi sur Internet), fichiers d'origine jamais modifiés.$\r$\n$\r$\nDéveloppé by alex.b.$\r$\n$\r$\nPrérequis : Windows 10 / 11 64 bits. Microsoft Office (Word, Excel, PowerPoint) pour les conversions de documents et PDF vers Word.$\r$\n$\r$\nMoteurs inclus : FFmpeg (GPL), Magick.NET / ImageMagick (Apache 2.0), PDFium (BSD), IA Real-ESRGAN / upscayl-ncnn (BSD / AGPL)."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Lancer ${APPNAME} maintenant"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchAsUser

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "French"

; lancement via l'Explorateur = avec les droits de l'utilisateur (l'appli demande l'admin elle-même si besoin)
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "${APPNAME} nécessite Windows 64 bits."
    Abort
  ${EndIf}
FunctionEnd

Function LaunchAsUser
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXENAME}"'
FunctionEnd

Section "${APPNAME}" SecMain
  SectionIn RO
  SetShellVarContext all
  SetRegView 64
  nsExec::Exec 'taskkill /f /im ${EXENAME}'
  Sleep 300
  SetOutPath "$INSTDIR"
  File "..\build\${EXENAME}"
  File "..\build\app.ico"
  SetOutPath "$INSTDIR\engines"
  File "..\engines\ffmpeg.exe"
  File "..\engines\Magick.NET-Q8-x64.dll"
  File "..\engines\Magick.NET.Core.dll"
  File "..\engines\Magick.Native-Q8-x64.dll"
  File "..\engines\pdfium.dll"
  File "..\engines\LICENCES.txt"
  SetOutPath "$INSTDIR\engines\ia"
  File "..\engines\ia\upscayl-bin.exe"
  SetOutPath "$INSTDIR\engines\ia\models"
  File "..\engines\ia\models\realesrgan-x4plus.param"
  File "..\engines\ia\models\realesrgan-x4plus.bin"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\Outils alex.b"
  CreateShortcut "$SMPROGRAMS\Outils alex.b\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\app.ico" 0 SW_SHOWNORMAL "" "${APPNAME} - by alex.b"
  CreateShortcut "$SMPROGRAMS\Outils alex.b\Désinstaller ${APPNAME}.lnk" "$INSTDIR\Uninstall.exe"
  CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\${EXENAME}" "" "$INSTDIR\app.ico" 0 SW_SHOWNORMAL "" "${APPNAME} - by alex.b"
  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayName"          "${APPNAME}"
  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayVersion"       "${VERSION}"
  WriteRegStr   HKLM "${UNINSTKEY}" "Publisher"            "${PUBLISHER}"
  WriteRegStr   HKLM "${UNINSTKEY}" "DisplayIcon"          "$INSTDIR\app.ico"
  WriteRegStr   HKLM "${UNINSTKEY}" "InstallLocation"      "$INSTDIR"
  WriteRegStr   HKLM "${UNINSTKEY}" "UninstallString"      '"$INSTDIR\Uninstall.exe"'
  WriteRegStr   HKLM "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "EstimatedSize" 190000
SectionEnd

Section "Uninstall"
  SetShellVarContext all
  SetRegView 64
  nsExec::Exec 'taskkill /f /im ${EXENAME}'
  Sleep 300
  Delete "$INSTDIR\${EXENAME}"
  Delete "$INSTDIR\app.ico"
  Delete "$INSTDIR\engines\ffmpeg.exe"
  Delete "$INSTDIR\engines\Magick.NET-Q8-x64.dll"
  Delete "$INSTDIR\engines\Magick.NET.Core.dll"
  Delete "$INSTDIR\engines\Magick.Native-Q8-x64.dll"
  Delete "$INSTDIR\engines\pdfium.dll"
  Delete "$INSTDIR\engines\LICENCES.txt"
  Delete "$INSTDIR\engines\ia\models\realesrgan-x4plus.param"
  Delete "$INSTDIR\engines\ia\models\realesrgan-x4plus.bin"
  RMDir  "$INSTDIR\engines\ia\models"
  Delete "$INSTDIR\engines\ia\upscayl-bin.exe"
  RMDir  "$INSTDIR\engines\ia"
  RMDir  "$INSTDIR\engines"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir  "$INSTDIR"
  Delete "$SMPROGRAMS\Outils alex.b\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\Outils alex.b\Désinstaller ${APPNAME}.lnk"
  RMDir  "$SMPROGRAMS\Outils alex.b"
  Delete "$DESKTOP\${APPNAME}.lnk"
  DeleteRegKey HKLM "${UNINSTKEY}"
SectionEnd
