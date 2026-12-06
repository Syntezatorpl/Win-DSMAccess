# Building, testing and releasing

This file is for people who build DSM Access for Windows from source or prepare a release. How to use the program is described in
[README.md](README.md).

## Requirements

- The .NET 10 SDK, version 10.0.404 or a later 10.0 feature band. `global.json` pins it (`rollForward: latestFeature`, no prerelease
  SDKs). If `dotnet --list-sdks` lists no 10.0 SDK, the `dotnet` on your PATH is older and cannot build `net10.0-windows`.
- Windows 10 or Windows 11, x64. Building and running the program need no administrator rights.
- For the installer only: Inno Setup 6.7 or later (https://jrsoftware.org/isdl.php). CI builds the installer with Inno Setup 6.7.1.
- Target frameworks: `net10.0` for DsmAccess.Core, `net10.0-windows` for the program and the tests. .NET 10 is a long-term support
  release, supported until 2028-11-14; .NET 8 and .NET 9 reached the end of support on 2026-11-10
  (source: https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json).
- The program runs on Windows 10 version 1607 or later (including LTSC 2021) and on Windows 11, x64 only. No other architecture is built
  or tested.

## Projects

- `DsmAccess.Core`: the DSM API client and the services of the modules, networking, TLS, QuickConnect, credential storage and file
  transfers. It has no user interface.
- `DsmAccess.WinForms`: the program, `dsm-access.exe`, with its windows. Its texts are in the language files `Languages/en.ini` and
  `Languages/pl.ini`, built into `dsm-access.dll` and read through the `Strings` class (`Strings*.cs`); see [TRANSLATING.md](TRANSLATING.md).
- `DsmAccess.Tests`: xUnit tests for both. The project sets `UseWPF` only to get the managed UI Automation client; the program itself uses
  Windows Forms only.

## Restore

- NuGet lock files (`packages.lock.json`) are committed, and builds are deterministic (`Directory.Build.props`).
- `NuGet.config` uses nuget.org as the only package source.
- `dotnet restore --locked-mode` fails when a lock file no longer matches its project.
- After you change a package reference, run `dotnet restore --force-evaluate` and commit the changed lock files.
- A publish with `-r win-x64` adds a `win-x64` section to the lock files of DsmAccess.Core and DsmAccess.WinForms. The committed lock files
  do not contain it. After a local publish, undo that change:

```powershell
git restore DsmAccess.Core/packages.lock.json DsmAccess.WinForms/packages.lock.json
```

## Known vulnerabilities in packages

- NuGet audit checks direct and transitive packages at every restore (`NuGetAuditMode=all`, level `low`).
- When the `CI` or `TF_BUILD` environment variable is `true`, the warnings NU1901 to NU1904 (a package with a known vulnerability) fail
  the build.
- To check by hand, with access to nuget.org: `dotnet list package --vulnerable --include-transitive`. A restore without an NU19xx warning
  does not prove that the advisory data was reached.

## Build and test

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build --filter "Category!=UI"
```

DsmAccess.Core and DsmAccess.WinForms treat compiler warnings as errors. The filtered test run is the standard check before every commit;
it needs no desktop session. GitHub runs the same three commands on Windows Server 2025 for every pull request and every push to `main` or `beta`
(`.github/workflows/ci.yml`); it does not run the UI tests. What the filtered test run does on the computer:

- Temporary folders: a test gets an empty folder `%TEMP%\dsmaccess-tests-<32 hex digits>` with an owner marker file next to it
  (`dsmaccess-tests-<32 hex digits>.owned`). The test process deletes its folders and markers when it exits. At its first use it also
  deletes marked folders older than 24 hours, left by an interrupted run. Folders without a marker and other names are never touched, and
  links inside a folder are removed as links, never followed (`DsmAccess.Tests\TestSupport\TestPaths.cs`). A few tests create a folder or
  file of their own directly in `%TEMP%` and delete it when they finish; such a folder has no marker, so one left by an interrupted run
  stays.
- Windows Credential Manager: `CredentialManagerSecretStoreTests` writes items under a unique test name (`dsmaccess.tests.<32 hex digits>`)
  and deletes them afterwards. No test touches the program's own items (`math65.dsmaccess.*`).
- Certificate stores: no test writes to a certificate store. The TLS test servers serve their certificate chains from memory, and
  `ManagedTlsTransportTests.Serving_a_chain_with_an_intermediate_writes_nothing_to_any_certificate_store` checks that the test certificates
  reach no user or machine store.

Hang guard: `DsmAccess.Tests.csproj` turns on the VSTest blame collector for every `dotnet test` run. A test that makes no progress for
5 minutes stops the run with exit code 1, and the message names the test. No memory dump is written; the results go to
`DsmAccess.Tests\bin\TestResults`. A test that uses `ManualTimeProvider` must advance it until every awaited cleanup has finished, or it
hangs; the `Harness` of `TerminalLifecycleTests` and the `Rig` of `TerminalBoundsTests` show how.

### Desktop UI tests

The 7 tests of the category `UI` (in `AllModulesUiTests`, `PopulatedModulesUiTests`, `SignInFlowUiTests` and `WindowsUiWalkthroughTests`)
start the real program, drive it with keyboard input (SendInput) and read its UI Automation tree.

- Each test uses only its own fixtures: a mock NAS on 127.0.0.1, an `APPDATA` folder `%TEMP%\dsmaccess-ui-<32 hex digits>` with a marker
  file (only that folder is deleted), and the `dsm-access.exe` process it started, which is ended with its child processes.
- The program runs with `DSMACCESS_SECRET_STORE=memory`, so it neither reads nor writes Windows Credential Manager.
- No test presses a copy command or reads the value of a password field. Failure messages mask test passwords, codes and tokens
  (`UiaRedactor`).
- The tests start the most recently built `dsm-access.exe` under `DsmAccess.WinForms\bin`, or the file named in the `DSMACCESS_EXE`
  environment variable.

Run them only in an isolated, unlocked, interactive session (a separate Windows user session, a virtual machine or an RDP session),
because they send keys to the foreground window. Do not use the keyboard or mouse while they run. A stolen foreground window can cause a
false timeout, so run a failing test again on its own before you trust the failure.

```powershell
dotnet build -c Debug
dotnet test DsmAccess.Tests -c Debug --no-build --filter "Category=UI"
```

To run one class only:

```powershell
dotnet test DsmAccess.Tests -c Debug --no-build --filter "FullyQualifiedName~PopulatedModulesUiTests"
```

When `DSMACCESS_SKIP_UI_TESTS` is `1`, `true` or `yes`, the test framework reports these tests as skipped, not passed, and starts nothing.
The same happens without an interactive desktop session. An unfiltered `dotnet test` therefore runs the UI tests unless the variable is
set. Report a UI test run as passed, failed or skipped. These tests do not check speech: a check with NVDA, JAWS or Narrator is a separate,
manual step.

## Release package

A release is one framework-dependent ZIP package for Windows x64 and an installer of the same files (see "Installer"). Neither contains
.NET runtime files: users install the .NET Desktop Runtime 10.0 for x64 themselves, as described under "Requirements" in
[README.md](README.md), or let the installer download it. No self-contained package is published.

```powershell
dotnet publish DsmAccess.WinForms -c Release -r win-x64 --self-contained false -p:ContinuousIntegrationBuild=true -o <out>
```

Use a new, empty output folder outside the repository. The output is about 9 MB: 10 files, no subfolders. `ContinuousIntegrationBuild`
writes `/_/` instead of the folder of your copy of the repository into `dsm-access.dll`, `DsmAccess.Core.dll` and their `.pdb` files.
Without it these files contain the full local path, including your Windows user name, and differ from one folder to another. As in CI,
it also turns a known vulnerability in a package (NU1901 to NU1904) into an error.

Release checklist:

1. The version in `Directory.Build.props` (`<Version>`) matches the top entry of `CHANGELOG.md`, and that entry has the release date.
2. The restore, the build and the filtered tests pass as described above. The UI tests have been run in an isolated session.
3. Publish into a new, empty folder with the command above.
4. The two license files are in the output folder next to `dsm-access.exe`: `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`.
   `DsmAccess.WinForms.csproj` copies them; if one is missing, the publish fails. `dotnet-LICENSE.txt` and `dotnet-ThirdPartyNotices.txt`
   are absent: only a self-contained publish adds them.
5. `dsm-access.runtimeconfig.json` lists `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` 10.0.0 under `frameworks`. It has no
   `includedFrameworks` section.
6. Start `dsm-access.exe` as a standard user, if possible on a computer with the .NET Desktop Runtime 10.0 for x64 and without a .NET
   SDK. The sign-in window, "DSM Access – logowanie" in Polish or "DSM Access – sign in" in English, appears within a few seconds. Esc
   closes it, and the process ends without an error.
7. Accessibility: Accessibility Insights for Windows or `inspect.exe` shows named controls in the sign-in window and in the module list. The
   lists of the program (`AccessibleListView`) appear as UI Automation `List` elements with the Grid and Table patterns, rows as `ListItem`
   elements and cells with their column headers. A plain `ListView` in details view would appear as `Table` on .NET 10.
8. A manual check with NVDA, JAWS or Narrator: Tab through the sign-in window, open the module list, open a module and close it with Esc.
   Record the result separately; the automated tests do not cover it.
9. Record `Get-FileHash <out>\dsm-access.dll` and compare it when you claim that a build is reproducible.
10. Undo the change to the lock files (see "Restore").
11. Compress the contents of the output folder into one ZIP file named `Win-DSMAccess_<version>_<architecture>.zip`, with the version
   from `Directory.Build.props` and the architecture `x64`. For version 1.0.0 the file is `Win-DSMAccess_1.0.0_x64.zip`:

```powershell
Compress-Archive -Path <out>\* -DestinationPath Win-DSMAccess_1.0.0_x64.zip
```

12. Build the installer from the same output folder, so that it holds the same files as the ZIP file (see "Installer"):

```powershell
.\installer\build-installer.ps1 -PublishDir <out>
```

13. On a computer or virtual machine without the .NET Desktop Runtime 10.0, as a standard user and with a screen reader: run the
   installer, leave the runtime option on, accept the UAC prompt of Microsoft's installer, and start the program from the last page.
   Then uninstall it in the list of installed apps in Windows Settings. CI installs only silently, with administrator rights and
   without a screen reader.
14. Attach the ZIP file and the installer to the release, with the names above: the update check of the program looks for exactly these
   names, and it installs a file only when GitHub gives a SHA-256 digest for it (GitHub computes it for every uploaded file).
15. The tag is `v<version>`, for example `v1.1.0`. The update check reads CHANGELOG.md from that tag and shows the sections whose heading
   is `## <version> (<date>)` for every version after the user's, so a released version must have its own heading there, not
   "Unreleased".

### Beta releases

A beta is a test version for users who choose the beta update channel in the program settings. It is prepared on the `beta` branch:

- The version has a pre-release part, for example `<Version>1.1.0-beta.1</Version>`, and CHANGELOG.md has a section
  `## 1.1.0-beta.1 (<date>)`.
- The tag is `v1.1.0-beta.1` on the `beta` branch, and the GitHub release is marked "Set as a pre-release". Its files have the same
  names as in a release: `Win-DSMAccess_1.1.0-beta.1_x64.zip` and `Win-DSMAccess_1.1.0-beta.1_x64_setup.exe`.
- The stable channel never offers a pre-release or a version with a pre-release part. The beta channel offers the newest of both, so a
  beta user gets 1.1.0 after 1.1.0-beta.2 (Semantic Versioning order).
- CI runs for every push to `beta` as for `main`.

### Trying an update without publishing a release

`DSMACCESS_UPDATE_SOURCE` points the program to a test server on this computer, `http://127.0.0.1:<port>/` or
`http://localhost:<port>/`, instead of GitHub; `off` turns updates off. The server answers like the GitHub API under that address:
`releases` (the list of releases, with `browser_download_url` addresses under the same address and `digest` values
`sha256:<hex>`), `contents/CHANGELOG.md?ref=<tag>` (the raw file) and the files themselves. Publish two versions with
`-p:Version=<version>` (and, for an installed copy, build their installers with `ISCC.exe /DAppVersion=<version> /DPublishDir=<out>`),
install or extract the older one and start it with the variable set. The UI tests turn the check at start off in their settings file.

## Installer

`installer\DsmAccess.iss` is an Inno Setup script for an installer of the same framework-dependent program.
`installer\build-installer.ps1` builds it:

```powershell
.\installer\build-installer.ps1
```

- Without `-PublishDir`, the script publishes with the command under "Release package" into a new temporary folder, deletes the folder
  afterwards, and undoes the change to the lock files when they had no other changes. With `-PublishDir <out>` it packages an existing
  publish folder and runs no publish. It refuses a self-contained publish.
- The version comes from `<Version>` in `Directory.Build.props`. The installer is
  `artifacts\installer\Win-DSMAccess_<version>_x64_setup.exe` (ignored by Git), or the same name in the folder given with `-OutputDir`.
- The script finds `ISCC.exe` on the PATH or in the usual folders of Inno Setup 7 and 6. `-Iscc <path>` names another one.

What the installer does:

- It installs for the current Windows user only, without administrator rights (`PrivilegesRequired=lowest`): the program goes into
  `%LOCALAPPDATA%\Programs\DSM Access`, the uninstall entry into `HKCU`, the shortcut into the user's Start menu, and on request a
  shortcut onto the desktop. It runs on Windows 10 version 1607 or later, x64 only. Its language is Polish on a Polish system and
  English otherwise, like the program. Its own texts, beyond the standard messages of Inno Setup, are in `installer/Languages/en.isl`
  and `pl.isl` (UTF-8 with a BOM, CRLF).
- It looks for a release 10.0.x of both `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` in the one folder where the .NET host
  of an x64 program looks: `DOTNET_ROOT_X64` or else `DOTNET_ROOT` when set, otherwise the location registered under
  `HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64` (32-bit registry view), otherwise `%ProgramFiles%\dotnet`. Like the host, it does
  not look further when that folder lacks the runtime. A preview and a version folder without its `.deps.json` do not count.
- When the runtime is missing, the task "installruntime" (on by default, also in silent installations) downloads
  `https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe`, Microsoft's link to the newest 10.0 release. Setup runs the file
  only if `Get-AuthenticodeSignature` in Windows PowerShell reports a valid signature of Microsoft Corporation. It runs it with
  `/install /passive /norestart` (`/quiet` in a silent installation); that installer asks for administrator rights itself. Afterwards
  Setup looks for the runtime again instead of trusting the exit code. Exit code 3010 makes Setup ask for a restart at the end.
- A download, signature or installation that fails leaves the runtime out and says so; DSM Access is installed anyway, and the last
  page offers to open https://dotnet.microsoft.com/download/dotnet/10.0 instead of starting the program.
- A running `dsm-access.exe` is closed through the Restart Manager after the user agrees, and is not started again.
- The uninstaller removes the program folder, the shortcuts and the uninstall entry. `%APPDATA%\DSMAccess`, the items in Windows
  Credential Manager and the .NET runtime stay.
- Setup always writes a log, `Setup Log <date> #<number>.txt` in `%TEMP%`.

The CI job "Installer" (`.github/workflows/ci.yml`) builds the installer and installs it silently twice for the runner's user:

1. With the runner's .NET: it checks the program folder, the Start menu shortcut, the uninstall entry and that Setup found the runtime,
   then uninstalls the program and checks that all three are gone.
2. Without the .NET 10.0 runtimes, which the job removes from the runner first: Setup must download Microsoft's installer, find a valid
   signature, run it and find the runtime afterwards, and `dsm-access.exe` must then start and keep running.

The job keeps the installer as a workflow artifact for 14 days. The interactive wizard, the UAC prompt and a screen reader are checked
by hand (step 13 of the release checklist).

## Code signing

No code signing is set up. `dsm-access.exe` and the installer are not signed (`Get-AuthenticodeSignature` reports `NotSigned`), so
SmartScreen may warn on first start. Signing would need a code signing certificate. Do not describe a binary as signed.
