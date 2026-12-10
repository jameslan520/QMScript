; 键鼠精灵 QMScript —— Inno Setup 安装脚本
; 精简版：不内置 .NET 10 运行时（约 27MB）。缺少运行时时由启动器提示并打开微软下载页。
; 编译：ISCC.exe "installer\键鼠精灵_安装包.iss"
; 源文件目录：publish\setup_src（由构建脚本组装，含最新主程序）

#define MyAppName      "键鼠精灵"
#define MyAppVersion   "1.6.0"
#define MyAppPublisher "QMScript"
#define MyAppExeName   "键鼠精灵.exe"
#define MyAppIcon      "..\src\QMScript.App\Resources\AppIcon.ico"
#define MySetupSrc     "..\publish\setup_src"

[Setup]
; 应用标识（GUID 固定，升级/卸载识别用）
AppId={{A7E4C1D9-3F62-4B8A-9D5E-1C0B7A2E6F83}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppSupportURL=https://github.com/
; 安装到用户目录（%LocalAppData%），无需管理员权限、不弹 UAC；
; 同时保证 {userappdata} 指向当前用户，示例与设置预置准确无误。
DefaultDirName={localappdata}\{#MyAppName}
DefaultGroupName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} v{#MyAppVersion}
SetupIconFile={#MyAppIcon}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=键鼠精灵_v{#MyAppVersion}_win-x64_安装包
; 版本信息写进安装包本体
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装包
VersionInfoTextVersion={#MyAppVersion}

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："; Flags: unchecked

[Files]
; —— 程序文件（安装目录）——
; 启动器（.NET Framework 4.8，检测 .NET 10 运行时后引导 App\键鼠精灵.exe）
Source: "{#MySetupSrc}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MySetupSrc}\{#MyAppExeName}.config"; DestDir: "{app}"; Flags: ignoreversion
; 主程序（.NET 10，含"关于"版本号显示等最新功能）
Source: "{#MySetupSrc}\App\{#MyAppExeName}"; DestDir: "{app}\App"; Flags: ignoreversion
Source: "{#MySetupSrc}\使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion

; —— 用户数据（%AppData%\QMScript，仅首次安装写入，不覆盖、卸载保留）——
; 注意：安装版不放 portable 标记，程序自动把脚本/设置写到 AppData
Source: "{#MySetupSrc}\Data\settings.json"; DestDir: "{userappdata}\QMScript"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#MySetupSrc}\Data\TextSnippets.json"; DestDir: "{userappdata}\QMScript"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#MySetupSrc}\Data\CodeTemplates.json"; DestDir: "{userappdata}\QMScript"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#MySetupSrc}\Data\Scripts\*.json"; DestDir: "{userappdata}\QMScript\Scripts"; Flags: onlyifdoesntexist uninsneveruninstall

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\使用说明"; Filename: "{app}\使用说明.txt"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行 {#MyAppName}"; Flags: nowait postinstall skipifsilent
