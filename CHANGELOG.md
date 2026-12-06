# Changelog

This file lists the changes in each released version of DSM Access for Windows, newest first.

## Unreleased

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
