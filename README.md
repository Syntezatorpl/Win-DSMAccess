# DSM Access for Windows

[Polska wersja tego pliku](README.pl.md)

DSM Access for Windows is a desktop program for managing a Synology NAS from Windows with a screen reader and the keyboard alone. The DSM
web interface is hard to use with a screen reader; this program offers the same everyday tasks in ordinary Windows windows, where every
control has a name, the Tab order is logical, and loading, results and errors are announced.

It is a Windows port of [DSM Access](https://github.com/math65/dsmaccess), the macOS app by Mathieu Martin. The port is written in C# with
Windows Forms and was designed with screen reader users in mind. The interface is in Polish and English.

The program is not affiliated with or endorsed by Synology Inc. Synology, DSM and the names of Synology packages are trademarks of
Synology Inc.

## Features

After you sign in, the program lists the modules your NAS offers. One entry opens one window. A module appears only when the matching
DSM package is installed on the NAS and the signed-in account may use it.

- System and storage: NAS information, a real-time resource monitor (CPU, memory, network, disks), services, processes, active
  connections, open files, storage pools, volumes, physical disks and external USB and eSATA devices.
- Files (File Station): browse folders, open a file in its Windows program with the saved changes uploaded back to the NAS, download
  files (several selected items arrive as one ZIP), upload files and folders, create, rename and delete, copy and move on the NAS,
  search, properties, favorites, ZIP archives and extraction, sharing links, and the NAS's background tasks. Copy, Cut and Paste
  (Ctrl+C, Ctrl+X, Ctrl+V) work through the Windows clipboard in both directions: between folders of the NAS, and between the NAS and
  File Explorer.
- Download Station: add download tasks from an address, magnet link or .torrent file, pause, resume and remove them.
- NAS administration: user accounts, groups and membership, shared folders and their permissions, file services including SMB settings,
  system logs, IP address blocking, and DSM update (an online update or a .pat file).
- Package Center: install, update, repair, start, stop and uninstall packages, install an SPK file from your computer, package sources and
  Package Center settings.
- USB Copy: create, edit, run and stop copy tasks, with schedules, file filters and the task log.
- Hyper Backup: start and cancel backups, browse backup versions, restore an item to its original place or elsewhere, and download a file
  from a backup.
- Container Manager: containers (start, stop, restart, force stop, reset, settings, details and a terminal), Compose projects, images
  (download, update, search, import and export), registries, networks and the Container Manager log.
- Virtual Machine Manager: power on, shut down, restart or force off virtual machines and view their details.
- Surveillance Station: enable and disable cameras, start and stop manual recording, and view or save a snapshot.

Signing in supports an address on the local network, a full https:// address and QuickConnect IDs, 2FA codes, Synology Secure SignIn
approval on the phone, and the forced password change that DSM can require.

## Requirements

- Windows 10 version 1607 or later (including LTSC 2021) or Windows 11, 64-bit (x64). The program needs no administrator rights.
- The .NET Desktop Runtime 10.0 for x64, from the [.NET 10.0 download page](https://dotnet.microsoft.com/download/dotnet/10.0) at
  Microsoft. Installing it needs administrator rights. The plain .NET Runtime is not enough, and neither is a later version such as
  .NET 11. The installer offers to download and install it when it is missing.
- A Synology NAS running DSM 7. The program was developed and tested with DSM 7.4.
- An account on the NAS. Most administration features need an account in the administrators group.

## Installation

A release on the [Releases page](https://github.com/Syntezatorpl/Win-DSMAccess/releases) can have two files with the same program: an
installer, `Win-DSMAccess_<version>_x64_setup.exe`, and a ZIP file, `Win-DSMAccess_<version>_x64.zip`. Version 1.0.0 has the ZIP file
only.

### With the installer

1. Download the installer and run it. It installs the program for your Windows user only, into
   %LOCALAPPDATA%\Programs\DSM Access, and needs no administrator rights. It adds DSM Access to the Start menu and, if you choose, to the
   desktop.
2. If the .NET Desktop Runtime 10.0 for x64 is missing, the "Select Additional Tasks" page offers to download it from Microsoft and
   install it; the option is on. The installer runs Microsoft's file only if it has a valid Microsoft signature, and Windows asks for
   administrator rights. If you turn the option off or the installation of the runtime does not succeed, DSM Access is still
   installed, and the last page offers to open the .NET download page.
3. On the last page, "Launch DSM Access" starts the program. It is offered only when the runtime is installed.

Installing a newer version over an installed one keeps the folder you chose. To remove the program, choose DSM Access for Windows in
the list of installed apps in Windows Settings. The uninstaller removes the program folder and the shortcuts. The settings, the data in
Windows Credential Manager (see "Location of application data and settings") and the .NET runtime, which other programs may use,
stay. Remove saved sign-in data in the sign-in window before you uninstall: File, Change profile, then "Forget sign-in data" or
"Delete profile".

The installer accepts the usual Inno Setup options, for example `/VERYSILENT /SUPPRESSMSGBOXES` for an installation without windows.
A silent installation also downloads and installs a missing runtime, which still asks for administrator rights; add
`/MERGETASKS="!installruntime"` to leave it out.

### From the ZIP file

1. Install the .NET Desktop Runtime 10.0 for x64 (see "Requirements"), unless it is already installed.
2. Extract the ZIP file into a folder of your choice, for example in your Documents folder.
3. Run dsm-access.exe.

A copy from the ZIP file changes nothing outside its own folder except the data described under "Location of application data and
settings". To remove it, delete the folder. Saved sign-in data is removed in the sign-in window first: File, Change profile, then
"Forget sign-in data" or "Delete profile".

Neither the program nor the installer is code-signed. On first start the SmartScreen filter may warn against running them.

## Updates

When the program starts, it asks GitHub whether a newer release is on the Releases page. If there is one, a window opens over the
sign-in window, or over the module list when a kept session was resumed, as soon as nothing else is going on there. It shows the new
version, how it will be installed and, in a text box you can read line by line, the changes of every version after the one you have,
from CHANGELOG.md (in English). Enter and Esc close the window without installing anything ("Not now"); "Download and install" starts
the update. Help, Check for updates in the module list checks at any time and says when you already have the newest version.

"Download and install" downloads the file of the release and checks its size and SHA-256 against the values GitHub gives for it. Then
the program closes as with Exit (it asks first if operations are still running) and a small window, "DSM Access – installing an
update", says what is happening. A copy installed with the installer is updated by the new installer, without windows or questions; a
copy from the ZIP file gets the files of the new ZIP file in its folder, and other files there, such as a `Languages` folder, stay. The
program then starts again, and the sign-in window says whether the installation succeeded. If it failed, the previous version stays and
the message says why.

In the program settings window (Ctrl+comma in the module list) you can turn off "Check for updates when the program starts" and choose
the update channel: "Stable" offers releases only; "Beta (test versions)" also offers versions marked as pre-releases on GitHub, which
come before a release and may contain errors. Neither channel offers a version older than the one you have.

## First start

1. Enter the NAS address. Examples: nas.local or 192.168.1.10 (HTTPS on port 5001 is assumed), https://nas.example.com (port 443),
   192.168.1.10:5001, or a QuickConnect ID written as qc:my-nas-id.
2. Enter your user name and password and press Enter.
3. If the NAS uses a self-signed certificate, the program shows its SHA-256 fingerprint and asks whether to trust it. Compare the
   fingerprint with the one shown in DSM before you accept.
4. If 2FA is on for your account, enter the 2FA code, or approve the sign-in in Secure SignIn on your phone.
5. The module list opens. Choose a module with the arrow keys and press Enter.

By default nothing is saved: the session lives in memory and the program signs out when it closes. The sign-in window has four separate
options, all off for a new connection:

- Save profile: keeps the address and user name (no password). The other three options need it.
- Remember password: fills in the password when you choose the profile. Other programs running under the same Windows account can read
  it.
- Keep me signed in after closing: the next start resumes the session without a password. Sign out ends the session and deletes it.
- Trust this device: later sign-ins can skip the 2FA code. The trust is stored on the NAS too and is revoked in DSM.

## Using the program with a screen reader

The program uses standard Windows controls, so screen readers read it with their usual commands. Lists are tables with column headers.
Read-only text, such as statuses, certificate fingerprints, logs and the container terminal, is in text boxes that you can read with the
arrow keys and whose content you can copy.

Keys that work in every window:

- Tab and Shift+Tab: next and previous control.
- Shift+F10 or the Applications key: commands for the selected items.
- Enter: the default command. Esc: close the window.

Keys of the module list and the module windows:

- Alt or F10: the menu bar. System and storage, NAS administration, Package Center and Container Manager have none. In Download Station,
  USB Copy, Hyper Backup, Virtual Machine Manager and Surveillance Station, the Actions menu holds every command of the module.
- F5: refresh, in the module windows. NAS administration refreshes with the Refresh button or Enter outside a list.
- Ctrl+Shift+T: the list of program operations (downloads, uploads and NAS tasks) and the history of this session's events.
- F1: the keyboard shortcuts of the current window.

The shortcuts of every window are listed in [docs/KEYBOARD.md](docs/KEYBOARD.md), and each module is described in more detail in
[docs/USER-GUIDE.md](docs/USER-GUIDE.md).

In confirmations of changes that cannot be undone, Enter and Esc both choose Cancel or No.

Windows that refresh on their own have a "Pause refresh" button, so your screen reader does not lose focus while the data updates.
Pausing never cancels anything on the NAS, and F5 still refreshes on request. Windows where only the displayed text pauses while the work
goes on (for example a transfer or the DSM update) use "Pause view refresh"; the final result is still announced and recorded.

Lists keep the selected row and the reading position when they refresh. Sorting is in the context menu (Shift+F10, "Sort by"), and the
column header says how the list is sorted.

## Good to know

- There is no need to keep the window of a running operation in front. Closing a module window does not stop a transfer or a NAS task;
  follow them in the operation list (Ctrl+Shift+T).
- A downloaded file is first written under a temporary name in the destination folder. The destination file is replaced only after the
  whole transfer has arrived and been checked; if a download fails or is canceled, an existing file stays as it was.
- The program does not repeat a command whose result it could not confirm. If the NAS stopped answering after the request was sent, the
  program tells you that the outcome is unknown and offers to check again instead of sending the command a second time.
- An http:// address sends your password and session without encryption. The program asks before it does that, every time.
- If the NAS requires a TLS version that Windows does not offer, the program uses its own TLS client. That client does not use the system
  proxy; add a proxy exception for the NAS address or enable TLS 1.2 in DSM if the connection fails.
- A DSM update cannot be undone or interrupted, and the NAS is unavailable while it installs (usually 10 to 20 minutes). The program
  sends the install command once and confirms success only after it reads the new DSM version.

## Location of application data and settings

- Saved profiles, passwords, sessions, device tokens and accepted certificates are stored in Windows Credential Manager, for the current
  Windows user only.
- An accepted certificate is bound to the NAS address and port. It is deleted with the last saved profile that uses that address; a
  renewed certificate has a new fingerprint and is checked again. A certificate accepted without saving a profile stays in Credential
  Manager; you can delete it there.
- Program settings (the interface language, the check for updates at start and the update channel) are in
  %APPDATA%\DSMAccess\settings.json.
- An update is downloaded into a folder `DSMAccess-update-<number>` in %TEMP%, which is deleted after the installation. If the installer
  fails, its log stays in %TEMP% as `DSMAccess-setup-<version>-<date>.log`, and the message names it.
- The program collects no telemetry data and shows no advertising. It connects only to your NAS, for QuickConnect IDs to Synology's
  QuickConnect servers, and to GitHub for updates (see "Updates"). The update check sends nothing but the name and version of the program.

## Language

The interface follows the Windows display language: Polish on a Polish system, English otherwise. To choose a language yourself, use
"Interface language" in the sign-in window or in the program settings window (Ctrl+comma in the module list). The change takes effect
after the program is restarted.

The texts of the program are in language files, one per language. A translation into another language can be tried out without
building the program, by putting its file into a `Languages` folder next to dsm-access.exe; [TRANSLATING.md](TRANSLATING.md) explains how
to write one.

## Known limitations

- Windows x64 only. There is no ARM64 build.
- The program and the installer are not code-signed, so SmartScreen warns on first start.
- Version 1.0.0 has no update check; from it, the next version has to be installed by hand once. A downloaded update is checked against
  the SHA-256 that GitHub gives for the file: this shows that it arrived whole from the release, not who built it, because the files are
  not signed.
- The program was tested against DSM 7.4. Other DSM 7 versions are expected to work but are not tested. Online DSM update was not tested on
  a real NAS with a pending update.
- Processes and services in System and storage are read-only, because the DSM API does not allow ending them.
- Hyper Backup restores one selected item at a time.
- USB Copy tasks with a setting the program does not recognize cannot be edited in the program; edit them in DSM.
- Some DSM settings are not available here. Where the program cannot read a DSM answer completely, it refuses to change that item and
  sends you to DSM instead of guessing.
- Windows Credential Manager can be unavailable in some network or service sessions; saved sign-in data does not work in such cases.

Problems and suggestions are welcome as issues on GitHub. Please mention the program version, your screen reader and its version, and
your DSM version. Please report security problems privately, as described in [SECURITY.md](SECURITY.md), which also explains how the
program stores sign-in data and checks certificates.

## Building from source

You need the .NET 10 SDK (version 10.0.404 or a later 10.0 feature band, see global.json).

```powershell
git clone https://github.com/Syntezatorpl/Win-DSMAccess.git
cd Win-DSMAccess
dotnet build -c Release
dotnet run --project DsmAccess.WinForms -c Release
```

Tests, publishing and the release checklist are described in [BUILD.md](BUILD.md). How to contribute is described in
[CONTRIBUTING.md](CONTRIBUTING.md). How the code is organized is described in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Acknowledgements

My thanks to Mathieu Martin for the work and effort put into the original DSM Access for macOS, which this program is based on
(version 1.4). Its design, its focus on screen reader users and its knowledge of the DSM API made this Windows port possible. The
original is at
[github.com/math65/dsmaccess](https://github.com/math65/dsmaccess).

## License

MIT License. See [LICENSE](LICENSE). The license keeps Mathieu Martin's copyright notice for the original program and adds the notice of
the port's author. The components the program uses and their licenses are listed in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
