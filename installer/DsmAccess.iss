; Installer of DSM Access for Windows, compiled with Inno Setup (BUILD.md, "Installer").
;
; - Installs for the current Windows user only, into %LOCALAPPDATA%\Programs\DSM Access, without administrator rights.
; - When the .NET Desktop Runtime 10.0 for x64 is missing, Setup offers to download Microsoft's installer of it, checks that the
;   file is signed by Microsoft and runs it. That installer asks for administrator rights itself. Without the runtime, DSM Access is
;   still installed, and the last page offers to open the .NET download page.
; - The uninstaller removes the program folder and the shortcuts. Settings in %APPDATA%\DSMAccess, items in Windows Credential
;   Manager and the .NET runtime, which other programs may use, stay.
;
; installer\build-installer.ps1 publishes the program and passes AppVersion, AppFileVersion, PublishDir and OutputDir.

#ifndef AppVersion
  #error Define AppVersion, for example ISCC /DAppVersion=1.0.0. installer\build-installer.ps1 takes it from Directory.Build.props.
#endif
#ifndef AppFileVersion
  #define AppFileVersion AppVersion
#endif
#ifndef PublishDir
  #error Define PublishDir: the folder of a framework-dependent win-x64 publish of DsmAccess.WinForms.
#endif
#ifndef OutputDir
  #define OutputDir "Output"
#endif

#define ShortName "DSM Access"
#define ExeName "dsm-access.exe"
; The newest .NET Desktop Runtime 10.0 for x64 from Microsoft, and the page to install it from by hand.
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
#define RuntimePageUrl "https://dotnet.microsoft.com/download/dotnet/10.0"

[Setup]
AppId={{09660121-C748-4180-8DCB-5FB250833B8F}
AppName=DSM Access for Windows
AppVersion={#AppVersion}
AppVerName=DSM Access for Windows {#AppVersion}
AppPublisher=Syntezatorpl
AppPublisherURL=https://github.com/Syntezatorpl/Win-DSMAccess
AppSupportURL=https://github.com/Syntezatorpl/Win-DSMAccess/issues
AppUpdatesURL=https://github.com/Syntezatorpl/Win-DSMAccess/releases
AppCopyright=Copyright (c) 2026 Syntezatorpl
VersionInfoVersion={#AppFileVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=DSM Access for Windows Setup

; Per user: no UAC prompt, the uninstall entry goes to HKCU, the shortcuts to the user's Start menu and desktop.
PrivilegesRequired=lowest
DefaultDirName={userpf}\{#ShortName}
DisableProgramGroupPage=yes
UninstallDisplayName=DSM Access for Windows
UninstallDisplayIcon={app}\{#ExeName}

; The program is built for x64 only and needs Windows 10 version 1607 or later (README.md, "Requirements").
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393

; Setup follows the Windows display language like the program: Polish on a Polish system, English otherwise.
ShowLanguageDialog=no
WizardStyle=modern
; A running copy of the program is closed through the Restart Manager after the user agrees; it is not started again.
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

OutputDir={#OutputDir}
OutputBaseFilename=Win-DSMAccess_{#AppVersion}_x64_setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[CustomMessages]
english.RuntimeGroup=.NET Desktop Runtime 10.0 for x64, required by the program and not found on this computer:
english.InstallRuntimeTask=Download it from Microsoft and install it (Windows asks for administrator rights)
english.RuntimeDownloadCaption=Downloading the .NET Desktop Runtime
english.RuntimeDownloadDescription=Setup is downloading the .NET Desktop Runtime 10.0 for x64 from Microsoft.
english.RuntimeDownloadFailed=The .NET Desktop Runtime could not be downloaded: %1%n%nDSM Access will be installed without it. At the end, Setup offers to open the .NET download page.
english.RuntimeSignatureInvalid=The downloaded file is not an installer signed by Microsoft, so Setup did not run it.%n%nDSM Access will be installed without the .NET Desktop Runtime. At the end, Setup offers to open the .NET download page.
english.RuntimeInstalling=Installing the .NET Desktop Runtime 10.0...
english.RuntimeInstallFailed=The .NET Desktop Runtime 10.0 is still not installed. The installation may have been canceled, or administrator rights were not granted.%n%nDSM Access is installed, but it will not start until the runtime is installed. At the end, Setup offers to open the .NET download page.
english.OpenRuntimePage=Open the .NET 10.0 download page (choose the .NET Desktop Runtime for Windows x64)
polish.RuntimeGroup=Środowisko .NET Desktop Runtime 10.0 dla x64, wymagane przez program, nie zostało znalezione na tym komputerze:
polish.InstallRuntimeTask=Pobierz je od firmy Microsoft i zainstaluj (Windows poprosi o uprawnienia administratora)
polish.RuntimeDownloadCaption=Pobieranie środowiska .NET Desktop Runtime
polish.RuntimeDownloadDescription=Instalator pobiera od firmy Microsoft środowisko .NET Desktop Runtime 10.0 dla x64.
polish.RuntimeDownloadFailed=Nie udało się pobrać środowiska .NET Desktop Runtime: %1%n%nDSM Access zostanie zainstalowany bez niego. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
polish.RuntimeSignatureInvalid=Pobrany plik nie jest instalatorem podpisanym przez firmę Microsoft, więc instalator go nie uruchomił.%n%nDSM Access zostanie zainstalowany bez środowiska .NET Desktop Runtime. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
polish.RuntimeInstalling=Instalowanie środowiska .NET Desktop Runtime 10.0...
polish.RuntimeInstallFailed=Środowisko .NET Desktop Runtime 10.0 nadal nie jest zainstalowane. Być może instalację anulowano albo nie przyznano uprawnień administratora.%n%nDSM Access jest zainstalowany, ale nie uruchomi się, dopóki środowisko nie zostanie zainstalowane. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
polish.OpenRuntimePage=Otwórz stronę pobierania .NET 10.0 (wybierz .NET Desktop Runtime dla Windows x64)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; Offered only when the runtime is missing. Silent installs select it too; /MERGETASKS="!installruntime" leaves it out.
Name: "installruntime"; Description: "{cm:InstallRuntimeTask}"; GroupDescription: "{cm:RuntimeGroup}"; Check: RuntimeMissing

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#ShortName}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"
Name: "{userdesktop}\{#ShortName}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#ExeName}"; Description: "{cm:LaunchProgram,{#ShortName}}"; Flags: nowait postinstall skipifsilent; Check: RuntimePresent
Filename: "{#RuntimePageUrl}"; Description: "{cm:OpenRuntimePage}"; Flags: shellexec nowait postinstall skipifsilent; Check: RuntimeMissing

[Code]
const
  RuntimeFileName = 'windowsdesktop-runtime-win-x64.exe';
  ErrorSuccessRebootRequired = 3010;

var
  RuntimeInstalled: Boolean;
  RuntimeDownloaded: Boolean;
  RestartNeeded: Boolean;
  DownloadPage: TDownloadWizardPage;

{ True when DotNetRoot holds a release 10.0.x of Framework. A preview does not count, because the program does not roll forward to
  one, and neither does a version folder without its .deps.json, which an uninstall can leave behind. }
function FrameworkInstalledIn(const DotNetRoot, Framework: String): Boolean;
var
  FrameworkDir: String;
  FindRec: TFindRec;
begin
  Result := False;
  FrameworkDir := AddBackslash(DotNetRoot) + 'shared\' + Framework + '\';
  if FindFirst(FrameworkDir + '10.*', FindRec) then
  begin
    try
      repeat
        Result := ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0)
          and (Pos('-', FindRec.Name) = 0)
          and FileExists(FrameworkDir + FindRec.Name + '\' + Framework + '.deps.json');
      until Result or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

{ dsm-access.runtimeconfig.json lists both frameworks; the Desktop Runtime installer brings both. }
function RuntimeInstalledIn(const DotNetRoot: String): Boolean;
begin
  Result := (DotNetRoot <> '')
    and FrameworkInstalledIn(DotNetRoot, 'Microsoft.NETCore.App')
    and FrameworkInstalledIn(DotNetRoot, 'Microsoft.WindowsDesktop.App');
  if Result then
    Log('.NET Desktop Runtime 10.0 for x64 found in ' + DotNetRoot);
end;

{ The one folder where the .NET host of an x64 program looks for .NET: DOTNET_ROOT_X64, or else DOTNET_ROOT, when set; otherwise the
  location registered by the x64 installers (32-bit registry view); otherwise the default folder. The host uses the first of these
  that is set even when the runtime is not there, so Setup does not look further either. }
function DotNetRoot: String;
begin
  Result := GetEnv('DOTNET_ROOT_X64');
  if Result = '' then
    Result := GetEnv('DOTNET_ROOT');
  if Result = '' then
    if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Result) then
      Result := '';
  if Result = '' then
    Result := ExpandConstant('{commonpf64}\dotnet');
end;

function DetectRuntime: Boolean;
var
  Root: String;
begin
  Root := DotNetRoot;
  Log('The .NET host of the program looks for .NET in ' + Root);
  Result := RuntimeInstalledIn(Root);
  if not Result then
    Log('.NET Desktop Runtime 10.0 for x64 not found.');
end;

function RuntimePresent: Boolean;
begin
  Result := RuntimeInstalled;
end;

function RuntimeMissing: Boolean;
begin
  Result := not RuntimeInstalled;
end;

function PowerShellQuote(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '''', '''''', True);
  Result := '''' + Result + '''';
end;

{ The runtime installer runs with administrator rights, so only a file with a valid Authenticode signature of Microsoft is run.
  The module is imported from Windows PowerShell's own folder: when Setup is started from PowerShell 7, the inherited PSModulePath
  points to PowerShell 7's module of the same name, which Windows PowerShell cannot load. }
function IsSignedByMicrosoft(const FileName: String): Boolean;
var
  Script: String;
  ResultCode: Integer;
begin
  Script := 'Import-Module ($PSHOME + ''\Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1''); ' +
    '$s = Get-AuthenticodeSignature -LiteralPath ' + PowerShellQuote(FileName) + '; ' +
    '''Signature: '' + $s.Status + '', '' + $s.StatusMessage + '' Signer: '' + $s.SignerCertificate.Subject; ' +
    'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate.Subject -match ''(^|, )O=Microsoft Corporation(,|$)'') { exit 0 }; exit 1';
  { The output goes into the setup log. }
  Result := ExecAndLogOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoLogo -NoProfile -NonInteractive -Command "' + Script + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode, nil)
    and (ResultCode = 0);
  if Result then
    Log('The downloaded runtime installer is signed by Microsoft.')
  else
    Log(Format('The signature check of the downloaded runtime installer failed (exit code %d).', [ResultCode]));
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if Progress = ProgressMax then
    Log(Format('Downloaded %s.', [FileName]));
  Result := True;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(CustomMessage('RuntimeDownloadCaption'), CustomMessage('RuntimeDownloadDescription'),
    @OnDownloadProgress);
end;

function InitializeSetup: Boolean;
begin
  RuntimeInstalled := DetectRuntime;
  Result := True;
end;

{ Any failure only leaves the runtime out: DSM Access is installed either way. }
function DownloadRuntime: Boolean;
begin
  Result := False;
  DownloadPage.Clear;
  DownloadPage.Add('{#RuntimeUrl}', RuntimeFileName, '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Result := True;
    except
      if DownloadPage.AbortedByUser then
        Log('The download of the .NET Desktop Runtime was canceled.')
      else
        SuppressibleMsgBox(FmtMessage(CustomMessage('RuntimeDownloadFailed'), [GetExceptionMessage]), mbError, MB_OK, IDOK);
    end;
  finally
    DownloadPage.Hide;
  end;

  if Result and not IsSignedByMicrosoft(ExpandConstant('{tmp}\' + RuntimeFileName)) then
  begin
    Result := False;
    SuppressibleMsgBox(CustomMessage('RuntimeSignatureInvalid'), mbError, MB_OK, IDOK);
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  if CurPageID = wpReady then
  begin
    { Also after Back from the Preparing page: a task cleared since an earlier download installs nothing. }
    RuntimeDownloaded := False;
    if WizardIsTaskSelected('installruntime') then
      RuntimeDownloaded := DownloadRuntime;
  end;
  Result := True;
end;

procedure InstallRuntime;
var
  Params: String;
  ResultCode: Integer;
begin
  WizardForm.StatusLabel.Caption := CustomMessage('RuntimeInstalling');
  WizardForm.FilenameLabel.Caption := '';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  if WizardSilent then
    Params := '/install /quiet /norestart'
  else
    Params := '/install /passive /norestart';
  try
    { ShellExec, not Exec: the runtime installer elevates itself, and ShellExec lets Windows show the UAC prompt. }
    if ShellExec('', ExpandConstant('{tmp}\' + RuntimeFileName), Params, '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    begin
      Log(Format('The .NET Desktop Runtime installer ended with exit code %d.', [ResultCode]));
      RestartNeeded := ResultCode = ErrorSuccessRebootRequired;
    end
    else
      Log('The .NET Desktop Runtime installer could not be started: ' + SysErrorMessage(ResultCode));
  finally
    WizardForm.ProgressGauge.Style := npbstNormal;
  end;

  { The exit code alone is not trusted: the result is what the .NET host will find. }
  RuntimeInstalled := DetectRuntime;
  if not RuntimeInstalled then
    SuppressibleMsgBox(CustomMessage('RuntimeInstallFailed'), mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and RuntimeDownloaded then
    InstallRuntime;
end;

function NeedRestart: Boolean;
begin
  Result := RestartNeeded;
end;
