; LightCut 轻剪 —— Inno Setup 安装包脚本
; 编译：installer\build-installer.ps1  或  ISCC.exe installer\LightCut.iss

#define MyAppName "LightCut 轻剪"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "LightCut"
#define MyAppURL "https://github.com/MYY114/LightCut"
#define MyAppExeName "LightCut.exe"
#define BuildDir "..\dist\LightCut-1.0.0-win-x64"

[Setup]
AppId={{9C3F6B2A-5D84-4E71-A6B0-3F1C8D2E4A57}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}
DefaultDirName={autopf}\LightCut
DefaultGroupName=LightCut
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=LightCut-{#MyAppVersion}-Setup
SetupIconFile=..\src\LightCut\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："

[Files]
Source: "{#BuildDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
function HasDotNet9Desktop(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App\9.*'), FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
  if (not Result) and FindFirst(ExpandConstant('{commonpf32}\dotnet\shared\Microsoft.WindowsDesktop.App\9.*'), FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
  if (not Result) and FindFirst(ExpandConstant('{localappdata}\Programs\dotnet\shared\Microsoft.WindowsDesktop.App\9.*'), FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
end;

procedure InitializeWizard();
var
  ErrorCode: Integer;
begin
  if not HasDotNet9Desktop() then
  begin
    if MsgBox('LightCut 需要 .NET 9 桌面运行时（Desktop Runtime）才能启动。' + #13#10#13#10 +
              '点击“是”打开微软官方下载页（约 60 MB）；也可以先完成安装，稍后再装运行时。',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/zh-cn/download/dotnet/9.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;
end;
