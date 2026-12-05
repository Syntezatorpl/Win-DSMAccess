# Changelog

This file lists the changes in each released version of DSM Access for Windows, newest first.

## Unreleased

- Files: Open and Download are now two commands. Open (Enter) opens a file in the program Windows uses for its type, from a copy in
  %TEMP%\DSMAccess\Opened, and the changes saved in that program are uploaded back to the NAS. Download (Ctrl+S) saves the selected
  items on this computer, as before.
- A save never overwrites a file that changed on the NAS after it was opened; the new window "Files opened from the NAS" (Ctrl+E)
  shows such conflicts and lets you replace the file on purpose. A file the account may not change opens read-only, and a file that can
  run code asks first.
- Ending the session with changes that may not have reached the NAS asks first, and those copies are kept.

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
