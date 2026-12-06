# Architecture

This document describes how DSM Access for Windows is built: its projects, its modules, the path of a request to DSM, and the rules that
hold across the code for security, accessibility and languages. It is meant for people who read or change the source.

- How to use the program: [README.md](../README.md).
- How to build, test and release it: [BUILD.md](../BUILD.md).
- How the program stores sign-in data and checks certificates, and how to report a security problem: [SECURITY.md](../SECURITY.md).
- How to contribute, including the rules for windows and texts: [CONTRIBUTING.md](../CONTRIBUTING.md).

Names in code format are types, files or folders of the source. A path such as `Networking/DsmTransport.cs` is relative to the project
that contains it.

## Projects

The solution `DsmAccess.sln` has three projects. The program depends on the core, the tests depend on both, and the core depends on
neither.

### DsmAccess.Core

- A class library for `net10.0` with no user interface. It does not reference Windows Forms.
- It contains the DSM client (address parsing, transport, API negotiation, sign-in), one service per module, the TLS and certificate
  rules, the QuickConnect resolver, the storage of profiles and secrets, file transfers, the list of the session's operations and the
  check for program updates (`Updates`, see "Program updates").
- Its only package is BouncyCastle.Cryptography, used by the program's own TLS client.
- It has no interface texts; those are in the `Strings` table of DsmAccess.WinForms. Its exception messages are technical English.

### DsmAccess.WinForms

- The program, `dsm-access.exe`, for `net10.0-windows`, built with Windows Forms only.
- One file per window, panel or shared helper, all in the project folder. The texts are in the language files `Languages/*.ini`, read
  through the `Strings*.cs` files (see "Languages").
- It owns everything that needs a screen: the sign-in window, the module list, the module windows, dialogs, announcements, focus and the
  settings file.

### DsmAccess.Tests

- xUnit tests for both projects. They use the internal types of both through `InternalsVisibleTo`.
- `TestSupport/FakeNas.cs` is an in-memory DSM: it answers `SYNO.API.Info` from a catalog and every other call from queued answers, so
  most tests run without a network.
- `UiAutomation` holds the desktop UI tests: they start the real program against a mock NAS on 127.0.0.1 and drive it through UI
  Automation. They belong to the category `UI`; [BUILD.md](../BUILD.md) explains how and where to run them.

## Program start and the session

`Program.Main` in DsmAccess.WinForms runs the program as a loop:

1. It sets the interface language from the settings file (see "Languages"). Started with `--apply-update`, it is the copy that installs
   an update, and nothing below happens (see "Program updates").
2. It chooses the secret store (`SecretStoreChoice`): Windows Credential Manager, or memory only when the environment variable
   `DSMACCESS_SECRET_STORE` is `memory`, as the UI tests set it. Any other non-empty value stops the start with an error.
3. It starts the check for a new version in the background, unless the user turned it off or the program was started after an
   installation (`--update-finished`).
4. It shows the sign-in window, `LoginForm`. A successful sign-in produces an `AppSession`.
5. It shows the module list, `MainHubForm`, until the user exits, signs out or changes the profile.
6. It ends the session's operations, then ends the session by the rule of `SessionEndPolicy`: a session the user chose to keep survives
   exit and change of profile, every other session is logged out on the NAS.
7. After "Change profile", "Sign out" or an expired session it returns to step 4. A stored session is resumed automatically only at
   program start.
8. When the user chose to install a downloaded update, it hands the update to the installing copy as its last step.

`AppSession` is the owner of everything that must outlive a window:

- the connection (`DsmTransport`), the sign-in service (`DsmAuthenticationService`) and the credential store (`CredentialStore`);
- the session's operations (`OperationRegistry`) and the history of its events (`NoticeHistory`);
- a running DSM update (`DsmUpgradeTracking`) and the Hyper Backup runs seen in this session;
- the section each multi-section window showed last (`NavigationMemory`);
- the NAS files opened in programs of this computer (`OpenedFileTracker`, looked at every two seconds by `OpenedFilesUi`), whose copies
  are deleted or, with changes the NAS may lack, kept when the session ends;
- the reaction to the end of the session (`SessionExpiryCoordinator`).

Windows receive the session and use it; they do not own any of this. Closing a window therefore does not cancel the session's
operations, and the following of a DSM update that is installing goes on.

When DSM answers a request with code 106, 107 or 119, the session is over. The transport clears the session ID first, so every later
request fails on the computer without being sent. `SessionExpiryCoordinator` raises its event once and cancels the session's work, and
the program returns to the sign-in window once with one explanation instead of an error in every open window. Nothing interrupted is
repeated after the next sign-in; the user checks it.

## Modules

After sign-in, `HubCatalog` in `Modules.cs` lists one entry per window. An entry is listed only when the NAS advertises the API its window
needs, for example `SYNO.FileStation.List` for Files or `SYNO.Docker.Container` for Container Manager. The two windows with sections use
the section rules of the window itself, so the list never offers a section the window cannot show. `MainHubForm.CreateWindow` creates
the window and `ModuleWindow.Prepare` adds what every module window shares: the title with the NAS and account, the operation list
(Ctrl+Shift+T) and the shortcut list (F1).

Each folder of DsmAccess.Core and the windows that use it:

- `Session`: profiles (`NasProfile`), the credential store (`CredentialStore` over `ISecretStore`, with `CredentialManagerSecretStore`
  and `InMemorySecretStore`), and the rules for ending a session (`SessionLifecycle.cs`). Window: `LoginForm`.
- `Networking`: address parsing (`AddressParser`), the transport (`DsmTransport`), API negotiation (`DsmCapabilities`), the DSM answer
  and errors (`DsmEnvelope`, `DsmException`), sign-in (`DsmAuthenticationService`), QuickConnect (`QuickConnectResolver`), redirects
  (`SafeRedirectHandler`), the http:// consent (`TransportSecurity.cs`) and the classification of download answers
  (`DownloadClassifier`). Windows: `LoginForm`, `TwoFactorForm`, `PasswordChangeForm` and `InsecureHttpPromptForm`.
- `Security`: the certificate policy (`ServerTrust.cs`: `ServerTrustPolicy`, `TlsPeerValidator`, `PinningHttpClientHandler`) and the
  program's own TLS client (`ManagedTlsHandler.cs` with `AdaptiveTlsHandler`, and `ManagedTlsConnection.cs`). Window:
  `CertificatePromptForm`, shown by the sign-in window before sign-in and by `SessionTrustPrompt` during the session.
- `SystemStorage`: `SystemService` (NAS information, resource monitor, services, processes, connections, open files, storage pools,
  volumes, disks, USB and eSATA devices). Window: `SystemStorageForm`, one window with a Section box.
- `FileStation`: `FileStationService`, the folder view state (`FileBrowser.cs`), upload planning (`UploadPlan`, `UploadSource.cs`), the
  File Station operations (`FileStationOperations.cs`: download, upload, saving an opened file, copy, move, delete, compress, extract) and
  the files opened in programs of this computer (`OpenedFiles.cs`: `LocalCopyStore` for the copies under %TEMP%\DSMAccess\Opened,
  `OpenedFileTracker` for saving their changes back with a version check). Windows: `FileStationForm`, `PropertiesForm`, `SearchForm`,
  `FavoritesForm`, `SharingLinksForm`, `ExtractOptionsForm`, `ConflictPolicyForm`, `BackgroundTasksForm` and `OpenedFilesForm`;
  `FileLauncher` hands a copy to the program Windows associates with its type.
- `DownloadStation`: `DownloadStationService`. Window: `DownloadStationForm`.
- `Administration`: `AdministrationService` (accounts, groups, shared folders and permissions, file services, logs, IP blocking),
  multi-step writes (`AdminWrites.cs`) and the DSM update (`DsmUpgrade.cs`, `DsmUpgradeTracking.cs`). Window: `AdministrationForm`, one
  window with a Section box and one panel per section (`UsersPanel` and `GroupsPanel` in `AccountPanels.cs`, `SharesPanel`,
  `FileServicesPanel`, `LogsPanel`, `BlockListPanel`, `UpdatePanel`), with the dialogs `NewAccountDialog`, `ShareCreateForm` and
  `SharePermissionsForm`. `AdminWriteUi` shows the result of a multi-step write and `UpgradeTrackingUi` the end of a DSM update.
- `Packages`: `PackageService`, installation and uninstall plans (`InstallPlan.cs`, `UninstallPlan.cs`) and the code signature rule
  (`SignaturePolicy.cs`). Windows: `PackageCenterForm`, `PackageSettingsForm`, `PackageSourcesForm`, `UninstallWizardForm` and
  `LiveOperationForm` for the progress of an installation.
- `UsbCopy`: `UsbCopyService`. Windows: `UsbCopyForm` and the editors in `UsbCopyDialogs.cs`.
- `HyperBackup`: `HyperBackupService` and the judgment of finished runs (`HyperBackupRuns.cs`). Windows: `HyperBackupForm`,
  `HyperBackupRestoreForm` and `TransferProgressForm` for a file downloaded from a backup.
- `Containers`: `ContainerService`, container creation (`ContainerCreation.cs`) and the terminal (`ContainerTerminalSession`,
  `ContainerTerminalSocket`, `TerminalFrameChannel`, `TerminalOutputBuffer`). Window: `ContainerManagerForm` with one tab per area
  (`ContainersPanel`, `ProjectsPanel`, `ImagesPanel`, `RegistriesPanel`, `NetworksPanel`, `DockerLogPanel`, all based on
  `ContainerPanel`), and the dialogs `ContainerCreateForm`, `ContainerDetailsForm`, `ContainerSettingsForm`, `ContainerTerminalForm`,
  `ImageArchiveForm`, `ImageSearchForm`, `NetworkContainersForm`, `ProjectCreateForm` and `ProjectDetailsForm`.
- `VirtualMachines`: `VirtualMachineService`. Window: `VmmForm`.
- `Surveillance`: `SurveillanceService`. Window: `SurveillanceForm`.
- `Transfer`: atomic downloads (`AtomicFileDownloader`, `TemporaryDownloadFiles`), one writer per destination (`DestinationRegistry`)
  and the checks of local paths (`DestinationPath`, `WindowsFileNames`, `LocalSaveErrors`). Used by every download; `SaveTargets.cs`
  in the program handles the save dialog side.
- `Operations`: the operation model and the session's list of operations (`OperationModel.cs`, `OperationRegistry.cs`). Windows:
  `OperationsForm` (Ctrl+Shift+T) and `OperationPreviewForm`, coordinated by `OperationsUi`.
- `Common`: small shared pieces: bounded parallel reads (`BoundedReads`), input checks, JSON helpers, the settings file
  (`JsonSettingsFile`) and `LatestValueCoalescer`, which passes only the latest of many values to another thread.

The five application windows (Download Station, USB Copy, Hyper Backup, Virtual Machine Manager and Surveillance Station) derive from
`ModuleFormBase`, which gives them the same layout: the Actions menu, a search box for the loaded list, the list, a read-only selection
box, a read-only status box and a row of at most four primary buttons followed by Refresh, the pause button and Close. Every action is
also in the Actions menu and in the list's context menu with the same handler; an action that is unavailable stays listed with its
reason.

## The path of a request to DSM

### Connection

1. `AddressParser` turns the address field into a target: a direct endpoint (scheme, host, port) or a QuickConnect ID.
2. For a QuickConnect ID, `QuickConnectResolver` finds and verifies a route to the NAS before anything else is sent.
3. `LoginForm` asks for the http:// consent when the endpoint uses plain HTTP (`TransportSecurity.AuthorizeAsync`), builds the
   certificate policy of the endpoint with its stored fingerprint (`CredentialStore.CreateTrustPolicy`) and creates the `DsmTransport`.

### Handlers

`DsmTransport` owns one `HttpClient` per connection. Its handlers, from the outside in:

- `SafeRedirectHandler` decides about every redirect before it is sent. The handlers below it never follow redirects themselves.
- For HTTPS, `AdaptiveTlsHandler` sends the request through the Windows TLS stack (`PinningHttpClientHandler`). Only when the Windows
  handshake fails for a protocol reason does it repeat the request through `ManagedTlsHandler`, the program's own TLS 1.2 and 1.3 client on
  BouncyCastle, and keep using that client for the connection. A certificate problem never switches to the own client.
- For plain HTTP, `PinningHttpClientHandler` is used directly.

Every TLS path, including the container terminal's WebSocket, checks the server certificate through the same `TlsPeerValidator` and
the connection's `ServerTrustPolicy`. Cookies that DSM sets stay in memory, in the cookie container of the connection.

### API negotiation

DSM describes its APIs through `SYNO.API.Info` at `/webapi/query.cgi`.

- Each service declares the APIs it implements as `DsmApi` values: a name and the range of versions the code was written for.
- An API that is not known yet is looked up on its own when it is first needed. Before sign-in, this is how `SYNO.API.Auth` is found
  for the login.
- Right after a successful sign-in, the transport asks for `query=all`. If that fails, the program logs out again and reports the
  failure.
- `DsmCapabilities` picks for each call the highest version that both the code and the NAS support. An entry whose path is not a safe
  relative CGI path, or whose version range is impossible, is set aside without blocking the other APIs; a malformed answer as a whole is
  refused.
- The module list, the sections of System and storage and NAS administration, and the tabs of Container Manager are offered only when
  the APIs they need are advertised.

### Requests and answers

- `DsmTransport.BuildUrl` builds `/webapi/<path>` on the endpoint's own scheme, host and port only.
- A GET carries all parameters in the query. The login is a POST with every parameter in the form body, so the password never appears in
  a URL. An authenticated POST carries `api`, `version`, `method`, `_sid` and `SynoToken` in the query and every other parameter in the
  form body, because DSM requires the session in the query.
- A value that contains the replacement character U+FFFD is not sent: it is what a damaged name looks like after decoding, and sending it
  back could name another file or object.
- Answers are read into memory only up to a limit per kind of answer (`DsmResponseLimits`, for example 64 MiB for JSON). Files stream to
  disk instead.
- `DsmEnvelope` parses the DSM answer (`success`, `data`, `error`). Errors become a `DsmException` with a `DsmErrorKind` and, where DSM
  gave one, its code. Texts that may contain a URL are cleaned of the session ID and SynoToken (`SecretRedaction`).
- The default timeout of a call is 20 seconds. `DsmRequestPolicy.SingleAttempt`, which every change must use, never repeats a request.
  `DsmRequestPolicy.Idempotent`, for reads, repeats a request once after a timeout.

### Sign-in

`DsmAuthenticationService` covers the password login, an upfront or requested 2FA code, Secure SignIn approval on the phone (it polls the
approval state every 5 seconds), the password change that DSM can require before sign-in, resuming a stored session, and logout. The
device token is requested from DSM only when "Trust this device" is checked. A sign-in that times out has an unknown outcome and is
never sent again automatically.

### Downloads

DSM reports an error inside a normal HTTP 200 answer, so a download answer cannot be judged by its status code or its declared type.
`DownloadClassifier` looks at the start of the answer (a possible DSM error up to 1 MiB) and decides whether it is the file, a DSM error
or a web page with a sign-in form, such as a login, captive portal or proxy page. Only the file reaches `AtomicFileDownloader`.

## Security decisions

The user-facing side of these decisions is described in [SECURITY.md](../SECURITY.md). This section names where each decision lives in
the code.

### Addresses

`AddressParser.Parse` applies these rules:

- A host name or IP address without a scheme, such as `nas.local` or `192.168.1.10`, means HTTPS on port 5001.
- A host with a port but without a scheme, such as `192.168.1.10:5001`, means HTTPS on that port.
- `https://` without a port means port 443; `http://` without a port means port 80. An explicit port is always used as given.
- `qc:<ID>` is a QuickConnect ID. `quickconnect.to/<ID>` and `https://quickconnect.to/<ID>` are accepted as the same.
- IPv6 literals are accepted with or without brackets. A user name or password inside the address (`user@host`) is refused, and so is
  any scheme other than `http` and `https`.

### QuickConnect

`QuickConnectResolver` asks `global.quickconnect.to` for the NAS's routes and tries the routes by name (SmartDNS) first, then a relay
through the control server that the first answer names. It uses its own client, which accepts only certificates that Windows trusts
and only hosts under `quickconnect.to` or `quickconnect.cn`. A route counts only after it proves that it is the requested NAS: its
`pingpong.cgi` answer must carry the MD5 hash of the server ID given by the QuickConnect server (the `ezid` check). No user name or
password is sent before that. Details are in [SECURITY.md](../SECURITY.md).

### Certificates

`ServerTrustPolicy` is a limited certificate exception for one host and port, not strict pinning. A certificate that Windows trusts is
accepted without looking at a stored fingerprint. Otherwise only an untrusted issuer, a name mismatch or the validity period can be
excused, by one SHA-256 fingerprint stored per host and port in Credential Manager after the user accepted it in
`CertificatePromptForm`. Any other host or port, including a redirect target, gets the plain Windows verdict. A refused handshake
travels in the exception of that very request (`CertificateRejectedException`), never through shared state. The program does not check
revocation lists. What is stored, and when it is deleted, is in [SECURITY.md](../SECURITY.md).

### Sign-in data and the four consents

`CredentialStore` keeps profiles and secrets in Windows Credential Manager as generic credentials of the current Windows user, through
`CredentialManagerSecretStore` (the `advapi32.dll` functions CredRead, CredWrite, CredDelete and CredEnumerate). The sign-in window has
four independent consents, all off for a new connection: "Save profile", "Remember password", "Keep me signed in after closing" and
"Trust this device". Every secret needs the saved profile. After a successful sign-in, `LoginForm` stores exactly the checked items and
deletes the unchecked ones. Without "Keep me signed in after closing", the session lives only in memory and is logged out when the
program closes. The names of the stored items are listed in [SECURITY.md](../SECURITY.md).

### http:// addresses

Plain HTTP is possible only for an address that the user typed or saved with `http://`. `TransportSecurity.AuthorizeAsync` asks before
every sign-in to such an address, and the resulting `InsecureHttpConsent` is never stored. `DsmTransport` refuses to send anything over
HTTP without a consent that covers exactly that endpoint. QuickConnect never uses HTTP, and a redirect never leaves HTTPS for HTTP.

### Redirects

`SafeRedirectHandler` follows a redirect only for GET and HEAD, only to the same scheme, host and port, at most three times and never to
an address already visited. A request with a body is never sent again, and cookies and authorization headers are not copied. A refused
redirect reaches the caller as the redirect answer itself, with the reason attached.

### Atomic downloads

`AtomicFileDownloader` writes a download to a temporary file in the destination folder and replaces the destination file only after
the transfer is complete:

- The temporary file is named `<file name>.part-<32 hex digits>`. It is in the destination folder so that the last step is a rename on
  the same volume. The 32 digits are 16 random digits and 16 check digits, so the program recognizes only its own temporary files.
- The file is created new, never opened over an existing file. When DSM announced the length, a different number of received bytes
  fails the transfer. Without an announced length, the end of the stream is taken as the end of the file, and the program does not call
  that a verification.
- On an error or a cancellation the temporary file is deleted and an existing destination file stays as it was.
- A temporary file left by a crash is deleted when a later download to the same folder starts (once per folder in each run of the
  program), if it is the program's own, older than 24 hours and not open.
- The destination path is used exactly as the user chose it. A name that Windows would change, such as one that ends with a dot or a
  space, is refused (`DestinationPath`). `DestinationRegistry` lets only one transfer of the program write one destination at a time.

### Commands with an unknown outcome

A command that changes something on the NAS is sent once. If the answer is lost after the request was sent, the outcome is unknown and
the program says so instead of sending the command again.

- `DsmException.OutcomeUnknown` marks such a failure. `DsmException.ProvesNotApplied` is true only for answers that prove that nothing
  was changed, such as a DSM error code or a refusal before anything was sent.
- A multi-step administration change (`AdminWrites.cs`) records each step as applied, rejected, not attempted, unknown or ended with the
  session. Applied steps are not undone, and a retry sends only what the NAS did not confirm.
- An edit of a shared folder or of the SMB settings first reads the current values again. If another client changed them since the window
  read them, nothing is sent (`DsmErrorKind.ConcurrentChange`).
- The DSM update sends its install command once. Success is confirmed only when the NAS reports the new version after its restart
  (`DsmUpgradeTracking`).
- A package is installed with DSM's code signature check requested (`SignaturePolicy.cs`). Only a separate consent for one operation turns
  the check off.

### The operation registry

`OperationRegistry` is the list of the session's long operations: File Station downloads, uploads, saves of opened files, copy, move,
delete, compress and extract. `OperationsForm` (Ctrl+Shift+T) shows it together with the session's event history.

- An operation belongs to the session, not to the window that started it. Closing its preview or its module window neither cancels nor
  forgets it.
- A new operation whose files overlap those of a running operation, with at least one of them writing, is refused. An overlap with an
  operation whose outcome is unknown is allowed only after the user agrees.
- The states are queued, running, cancel requested, succeeded, partially succeeded, failed, canceled and outcome unknown. A cancel request
  is shown as requested until the work confirms it.
- "Check again" on an operation with an unknown outcome only reads the state of the NAS task (`TrackedOperation.Reconcile`); it never
  sends the command again.
- When the session ends, transfers are stopped and NAS tasks are no longer followed; the tasks themselves go on on the NAS.

### The clipboard of File Station

File Station has one Copy, Cut and Paste, on the Windows clipboard, for both directions.

- Copy and Cut in the program put a `NasDataObject` on the clipboard (`ShellClipboard.cs`). It offers the items as virtual files
  (FileGroupDescriptorW and FileContents as a stream), so File Explorer can paste them like files from another computer. The object
  lives on its own STA thread (`ClipboardOwnerThread`), because File Explorer reads the streams with blocking calls that must not stop the
  windows of the program. The formats that exclude it from clipboard history, the cloud clipboard and clipboard monitors are offered too.
- `ClipboardExport` (DsmAccess.Core) lists the items to the last file as soon as they are copied (`ExportPlan`, paged to DSM's own
  total; a gap fails the whole listing). Each paste in File Explorer is one operation of the registry (`CopyToComputer` or
  `MoveToComputer`). A file counts as handed over only when exactly its listed size arrived and the NAS ended the transfer without an
  error; otherwise the read fails and File Explorer does not keep the file.
- After Cut, the originals on the NAS are deleted only when File Explorer reports the paste as a completed move (Paste Succeeded or the
  end of an asynchronous extraction with the move effect), only the top-most items handed over completely (`ExportPlan.RemovableAfter`),
  and only when a new listing shows them unchanged (`ExportPlan.UnchangedSince`).
- Paste in the program asks `NasClipboard.Current` first: items of the NAS that are still on the clipboard are copied or moved by a NAS
  task, after `NasPasteRules` refused a paste into their own folder or a folder into itself. Otherwise the file drop list of the
  clipboard is uploaded; Preferred DropEffect tells a Cut in File Explorer from a Copy. After a Cut, `UploadWork` deletes a local file
  only when the NAS shows it with the size that was sent and the file is unchanged here, and a folder only when the run reached its end
  and the folder is empty.

## Accessibility

The rules for building windows are listed in [CONTRIBUTING.md](../CONTRIBUTING.md). These shared pieces carry them out:

- `DialogUi` creates labelled controls, buttons, tables and the window setup. `DialogSizing` scales a window's design size to the
  display scale and keeps it inside the working area of its monitor.
- `AccessibleListView` is the list of every window. It reports itself as a UI Automation List that keeps the Table pattern, the rows and
  the column headers, so NVDA reads a row with its column names and offers its table commands. It also reports the focused row when the
  selection is extended with Shift and the arrow keys.
- `ListSync` updates a list in place by a stable key of each object, so an automatic refresh keeps the selection and the reading
  position. `ColumnSorter` sorts only on an explicit command ("Sort by" in the context menu and the Actions menu, or a click on a column
  header); the header of the sorted column says the direction, and sorting on every refresh is a separate option that is off by default.
- `ReadOnlyTextBox` is the read-only text box of statuses, details and messages. It is a tab stop and does not select its whole text when
  it gets the focus, so a screen reader does not read it twice.
- `ConfirmDialog` shows the question in a read-only text box. In a confirmation of a change that cannot be undone, Enter and Esc both
  choose Cancel or No.
- `Announcer` raises UI Automation notifications by kind (`NoticeKind`: progress, result, background completion, warning, failure).
  Results, completions, warnings and failures never replace one another. Progress is delayed by 0.8 seconds, dropped when a result
  comes first, and spoken at most every 3 seconds. A window also shows the announced text in a focusable status box, and outcomes are
  kept in the session's event history.
- A refresh never moves the focus. Before a control that has the focus is disabled, `UiFocus.BeforeDisabling` moves the focus to the
  status box, so the screen reader does not fall silent.
- Access keys are unique in each window, tab page and section; `AccessKeyTests` checks this in every built-in language.
- `WindowsSecretClipboard` (`SecretClipboard.cs`) copies a password with the requests that clipboard history, cloud clipboard and
  clipboard monitors skip it.

### Pause semantics

Views that change on their own have one of two pause buttons.

"Pause refresh" and "Resume refresh" (in Polish "Wstrzymaj odświeżanie" and "Wznów odświeżanie") are in views that poll the NAS:
the five application windows based on `ModuleFormBase`, the live sections of System and storage, the Containers and Log tabs of
Container Manager, the container details, and the list of File Station background tasks. While the view is paused, the program reads
nothing from the NAS for it; F5 still refreshes on request. Pausing never stops anything on the NAS.

"Pause view refresh" and "Resume view refresh" (in Polish "Wstrzymaj odświeżanie widoku" and "Wznów odświeżanie widoku") are in views
where the work and its polling go on and only the presentation stops changing: the operation preview, the operation list, the progress
window of a package installation or image download, the progress window of a file downloaded from a backup, the DSM update panel and the
container terminal. A pause never cancels the operation, and its final outcome is still announced and recorded in the event history
while the view is paused.

Progress windows and the operation preview update their status at most every 500 milliseconds, with the latest value winning, and the
operation list refreshes once a second.

## Languages

- Every text the user sees or hears is in a language file, `Languages/<code>.ini` in DsmAccess.WinForms: `en.ini` (the reference) and
  `pl.ini`. The format and the steps of a translation are in [TRANSLATING.md](../TRANSLATING.md).
- The code reads the texts through the `Strings` class, a static partial class in 24 files `Strings*.cs`. Each member reads its text by
  key, `L("Key")`, and passes the values that the text names, `L("Key", ("name", value))`; `TextTemplate` inserts them as string
  interpolation would. A key without a usable text in the chosen language gets the English text.
- `UiLanguages` loads the languages once: the files built into dsm-access.dll (embedded resources), then the files of a `Languages`
  folder next to dsm-access.exe, which add a language or replace texts of a built-in one. A text of any file other than the built-in
  English is used only when en.ini has the key and the placeholders are exactly those of the English text. `LanguageFile` reads one file
  and never throws for its content.
- An accessible name is derived from its label or button text: without the `&` of the access key (`Strings.Plain`) and, for a label,
  without the trailing colon or ellipsis.
- At start, `Program.Main` calls `Strings.SetLanguage` with the setting `uiLanguage`: the code of an available language chooses it, and
  any other value (`system` by default) follows the Windows display language (the exact culture, then its language, otherwise
  English).
- The language is chosen in the sign-in window or in the program settings window (Ctrl+comma in the module list). The change takes effect
  after a restart.
- Dates written with month or weekday names use the interface language; numbers and dates written only with digits keep the Windows
  regional format (`Strings.DateNamesCulture`).
- Many tests check texts, so a change of a text updates its tests in the same change. `LanguageFilesTests` checks that the code and
  en.ini use the same keys and placeholders, that pl.ini is complete and that every built-in file reads without a problem.

### The settings file

`AppSettings` stores non-secret preferences in `%APPDATA%\DSMAccess\settings.json`: the interface language (`uiLanguage`), the last
used profile (`lastProfileId`), the check for updates at start (`checkForUpdatesAtStartup`, true when missing) and the update channel
(`updateChannel`, `stable` or `beta`; stable when missing). `JsonSettingsFile` writes the file atomically: it writes a temporary file in the same folder, flushes it
and moves it over the old one. A file that cannot be read, is not a JSON object or has a newer `schemaVersion` is reported and never
overwritten. Secrets are never written to this file.

## Program updates

The program looks for its own new versions in the releases of its GitHub repository and installs one only after the user chose
"Download and install".

The check (`DsmAccess.Core/Updates`):

- `UpdateSource` reads `GET /repos/Syntezatorpl/Win-DSMAccess/releases` without a token; the request carries only the User-Agent
  `DSMAccess-for-Windows/<version>`. `ReleaseFeed` keeps the releases whose tag is a version (`ReleaseVersion`, Semantic Versioning:
  1.1.0-beta.2 comes before 1.1.0) and leaves drafts out.
- The stable channel offers only releases that are not marked as pre-releases and have no pre-release part; the beta channel offers
  both. A channel offers only a version newer than the installed one, so neither ever goes back.
- The changes shown are the sections of CHANGELOG.md, read from the tag of the offered release, for every version after the installed
  one up to the offered one (`Changelog`). Without such sections the descriptions of the releases in between are used. Markdown becomes
  plain text with one line per paragraph or list item, so a screen reader reads it line by line.
- `UpdateEndpoint` is GitHub unless the environment variable `DSMACCESS_UPDATE_SOURCE` says otherwise: `off` turns updates off, and an
  `http://127.0.0.1:<port>/` or `http://localhost:<port>/` address points the check to a test server on this computer that answers like
  the API. Every other value turns updates off. Files are downloaded only from the release download addresses of the endpoint.

The offer (`AppUpdates`, `UpdateForm`):

- The check at start runs in the background. Its offer opens once per run, over the sign-in window or the module list, only when that
  window is the active window, no dialog is open over it and no sign-in is running: an offer never interrupts what the user is doing.
- Enter and Esc in `UpdateForm` answer "Not now", because the window can open while the user types in the sign-in window. The status
  box changes only when the stage changes, and each change is announced; the download progress is shown by the progress bar alone.
- The file for this copy is the installer when Setup installed the program into its folder (the uninstall entry of the AppId of
  `installer\DsmAccess.iss` in HKCU names the folder, and `unins000.exe` is there), otherwise the ZIP file. Without that file, without a
  SHA-256 digest from GitHub, or when a ZIP copy's folder is not writable, the window says why and offers only the release page.
- `UpdateSource.DownloadAsync` writes `<name>.partial` in a new folder `%TEMP%\DSMAccess-update-<guid>` (with a marker file) and gives it
  its name only when its size and SHA-256 equal what GitHub gives. A ZIP package is extracted there (`PortablePackage.Extract` refuses
  entries outside the folder) and must contain `dsm-access.exe` of the offered version.

The installation (`UpdateRunner`):

- The program closes as with Exit, so the session ends the usual way (the user can still keep the program open; then the update is
  dropped). As its last step `Program.Main` copies its own files into the update folder and starts that copy with
  `--apply-update <update.json>`. Nothing in the program folder is in use while the update is installed.
- The copy shows "DSM Access – installing an update", waits for the program to end, then either runs Setup with
  `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /LOG=...` after checking its SHA-256 again, or replaces the files of the ZIP copy
  (`PortablePackage.Install`: each replaced file goes into a backup folder in the program folder first and is put back on a failure;
  other files, such as a `Languages` folder, stay). It counts the installation as done only when `dsm-access.exe` in the program folder
  has the new version.
- It writes `result.json` and starts the program with `--update-finished <folder>`. The program says in the sign-in window how the
  installation went, deletes the update folder and offers nothing at start in that run. The installing copy is the version that
  downloaded the update and the program it starts may be the new one, so a later version must keep reading `result.json` and accepting
  `--update-finished`.

## Where to start reading

- To follow a sign-in: `LoginForm.ConnectAsync`, then `DsmTransport` and `DsmAuthenticationService.SignInAsync`.
- To follow a module: its entry in `MainHubForm.CreateWindow`, its window, and the service of the same name in DsmAccess.Core.
- To follow a download: `FileStationOperations.cs`, `DsmTransport.DownloadToFileAsync`, `DownloadClassifier` and
  `AtomicFileDownloader`.
- To add a DSM call: declare the API as a `DsmApi` with the version range you implement, send it through `DsmTransport` with
  `DsmRequestPolicy.SingleAttempt` if it changes anything, and add a test with `FakeNas`.
