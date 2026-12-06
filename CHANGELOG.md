# Changelog

This file lists the changes in each released version of DSM Access for Windows, newest first.

## 1.1.0 (2026-12-07)

- An installer, `Win-DSMAccess_<version>_x64_setup.exe`, next to the ZIP file. It installs the program for the current Windows user,
  into %LOCALAPPDATA%\Programs\DSM Access, without administrator rights, with a Start menu shortcut, an optional desktop shortcut and
  an uninstaller. When the .NET Desktop Runtime 10.0 for x64 is missing, it offers to download Microsoft's installer, runs it only with
  a valid Microsoft signature, and otherwise offers the .NET download page.
- The texts of the interface are in language files, one per language (`en.ini`, `pl.ini`), built into the program. A `Languages`
  folder next to dsm-access.exe can add a language or change texts without building the program. A text that is missing or broken
  in a translation is shown in English. See [TRANSLATING.md](TRANSLATING.md).
- Updates of the program from its GitHub releases. At start, and with Help, Check for updates, the program looks for a newer version and
  shows the changes of every version after yours in a text box you can read line by line. "Download and install" downloads the file,
  checks its size and SHA-256 against the values GitHub gives, closes the program, installs the update without questions (by the
  installer, or by replacing the files of a copy from the ZIP file) and starts the program again, which says whether the installation
  succeeded. Enter and Esc in the update window never start a download.
- Program settings: "Check for updates when the program starts" (on by default) and the update channel, Stable or Beta (test versions
  released as pre-releases).
- Files: Open and Download are now two commands. Open (Enter) opens a file in the program Windows uses for its type, from a copy in
  %TEMP%\DSMAccess\Opened, and the changes saved in that program are uploaded back to the NAS. Download (Ctrl+S) saves the selected
  items on this computer, as before.
- A save never overwrites a file that changed on the NAS after it was opened; the new window "Files opened from the NAS" (Ctrl+E)
  shows such conflicts and lets you replace the file on purpose. A file the account may not change opens read-only, and a file that can
  run code asks first.
- Ending the session with changes that may not have reached the NAS asks first, and those copies are kept.
- Files (File Station): one set of Copy (Ctrl+C), Cut (Ctrl+X) and Paste (Ctrl+V) on the Windows clipboard replaces "Paste files from
  Windows" and the separate copy, move and paste on the NAS (Ctrl+Shift+V is gone). Items copied or cut in the program can be pasted in
  another NAS folder or in File Explorer; files copied or cut in File Explorer can be pasted into a NAS folder. Every paste, in File
  Explorer too, is an operation of the program with its progress and result. After Cut, the originals are deleted only for items
  confirmed whole at the destination and unchanged at the source.
- Files: Copy to (Ctrl+Shift+C) and Move to (Ctrl+Shift+X) open a NAS folder chooser where the folder can also be typed as a path.
- Choose a folder on the NAS: the folder path can be typed; Enter chooses the typed folder once the NAS has listed it.

## 1.0.0 (2026-12-04)

The first public release: a Windows port of DSM Access 1.4 for macOS by Mathieu Martin, written in C# with Windows Forms, with a Polish
and an English interface.

- Sign-in with an address on the local network, a full https:// address or a QuickConnect ID, 2FA codes, Secure SignIn approval on the
  phone, and the forced password change that DSM can require.
- Four separate options for what is stored in Windows Credential Manager: the profile, the password, the session and the trusted-device
  token. Nothing is stored by default.
- A self-signed or otherwise untrusted certificate is shown with its SHA-256 fingerprint before it can be accepted. The acceptance applies
  to that certificate on that host and port only.
- Modules: System and storage, File Station, Download Station, NAS administration (accounts, groups, shared folders and their
  permissions, file services, logs, IP blocking and DSM update), Package Center, USB Copy, Hyper Backup, Container Manager, Virtual Machine
  Manager and Surveillance Station.
- A list of the program's operations (Ctrl+Shift+T) for downloads, uploads and NAS tasks, also after their window is closed.
- Downloads replace an existing file only after the whole file has arrived and been checked.
- A command whose result is unknown is never sent again automatically; the program offers to check the result instead.
- Standard Windows controls with accessible names and a logical Tab order, lists as tables with column headers, "Pause refresh" in views
  that refresh on their own, and the keyboard shortcuts of each window under F1.
- The release package is one ZIP file for Windows x64. It needs the .NET Desktop Runtime 10.0 for x64, installed separately. The
  program is not code-signed.
