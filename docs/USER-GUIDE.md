# User guide

[Polska wersja tego pliku](USER-GUIDE.pl.md)

This guide describes how the windows of DSM Access for Windows behave, module by module. It adds to [README.md](../README.md), which
covers installation, the first start, the sign-in options and the basics of using the program with a screen reader. The keys of every
window are listed in [KEYBOARD.md](KEYBOARD.md). How the program stores sign-in data and checks certificates is described in
[SECURITY.md](../SECURITY.md).

Names of windows, fields and buttons are given as they appear in the English interface.

## Signing in

- Choosing a saved profile fills in the address and the user name, and with "Remember password" also the password. The sign-in still
  starts only when you press "Sign in". At program start, a session kept with "Keep me signed in after closing" is resumed
  automatically.
- If an HTTPS address reaches a port that answers with plain HTTP, the program says so. Use the HTTPS port (5001 by default), or enter
  the address as http://address:5000 if you accept an unencrypted connection.
- A sign-in or a forced password change that runs out of time is not sent again, because the program cannot tell whether the NAS
  received it. Try again yourself.
- When DSM requires a new password, type it twice, in "New password" and "Confirm new password".
- "Trust this device" stores only the device token; it saves no password and no session. "Forget sign-in data" deletes the token on this
  computer, but the NAS keeps the device in its list of trusted devices until you remove it in DSM.
- "Sign out" ends the session on the NAS and deletes the stored session; the profile, the password and the device token stay. "Exit"
  and "Change profile" keep a session that you chose to keep, and sign out otherwise.
- When DSM ends the session, every window of the session closes and the sign-in window opens with an explanation. An interrupted
  operation is not repeated; check its result after you sign in again.

## The module list and the session

- The module list has three columns: Module, Group and Window sections. One entry opens one window.
- System and storage and NAS administration have several sections. Choose one in the Section box at the top of the window: the arrow keys
  switch the section at once, and Tab moves into it. When you open the window again in the same session, it starts at the section you
  used last.
- The Session status box below the list shows the NAS, the account, the address, whether the connection is encrypted, the number of
  running operations, new entries in the event history and, while one is being followed, the state of a DSM update.
- Closing a module window does not stop its operations. If some are still running, the program says how many and reminds you of
  Ctrl+Shift+T.
- "Program settings" (Ctrl+comma) holds the settings of the program itself: the interface language, "Check for updates when the program
  starts" and the update channel (Stable or Beta). The settings of the NAS, such as accounts, shared folders, services and the DSM
  update, are in NAS administration.
- Help, Check for updates looks for a new version of this program on GitHub. The window says whether you have the newest version or shows
  the new one with the changes since yours; "Download and install" downloads it, closes the program as Exit does, installs it and starts
  the program again. Enter and Esc close the window without installing ("Not now", or "Close"); during the download, Esc cancels it. The
  same window opens by itself after the program starts when a new version is found, unless the check at start is turned off.
- If operations are running when you exit, sign out or change the profile, the program asks first, and No keeps the session. Ending the
  session stops downloads and uploads: local files stay as they were, and a file being uploaded may not arrive. Copying, moving,
  deleting and archives go on on the NAS, but the program no longer follows them. The following of a DSM update stops too; the
  installation itself goes on.

## Working in the windows

### Application windows

- Download Station, USB Copy, Hyper Backup, Virtual Machine Manager and Surveillance Station share one layout: a search box, the list,
  the Selection box, the status box and at most four main buttons, followed by Refresh, "Pause refresh" and Close.
- Every command of these windows is also in the Actions menu and in the context menu of the list. A command that cannot be used at the
  moment stays in the menus, and its description says why.
- The search box filters only the list already loaded from the NAS. Its label names the columns it searches, for example "name, state,
  folder".
- The Selection box says how many rows a command applies to. Download Station and Surveillance Station let you select several rows; the
  other three work on one row at a time.
- Download Station and Surveillance Station say when a list is incomplete: when the NAS reports more items than the program shows (at
  most 10,000 downloads or 2,000 cameras). When the NAS reports no total, the program says that the list is not confirmed to be complete.

### Automatic refresh

- Download Station and Virtual Machine Manager refresh every 5 seconds, Surveillance Station every 10 seconds, and Hyper Backup and USB
  Copy every 3 seconds while a task is running.
- Container Manager refreshes the Containers and Log tabs and the container details every 5 seconds, while they are shown.
- In System and storage, Resource monitor, Services, Processes and External devices refresh every 5 seconds after you press "Resume
  refresh". Automatic refresh is off whenever you open a section.
- The File Station background tasks refresh every 3 seconds while a task is running, and the operation list refreshes every second.
- While "Pause refresh" is on, the program reads nothing from the NAS for that window. Nothing stops on the NAS: File Station tasks,
  containers, downloads and backups go on. Refresh (F5 where the window has it) still reads the data on request.
- While "Pause view refresh" is on, a final outcome is still added as the last line of the status box, without moving the cursor.
- "Keep sorted" in "Sort by" sorts the list again at every refresh. It is off by default, because moving rows can make a screen reader
  lose its place.

### The operation list and the event history

Ctrl+Shift+T opens "Program operations" from the module list or from any module window.

- The list "Operations of this session" shows downloads, uploads and the File Station tasks the program started (copy, move, delete,
  compress and extract), including those started in windows that are already closed.
- The columns are Operation (kind, name and state), Target (what and where to), State and Progress.
- "Operation details" describes the selected operation. For a download, its Target and Items lines give the full local path; the message
  at the end of a download names only the file and its size.
- "Show preview" opens the progress window again. "Cancel operation" asks the work to stop and is available only while the operation can
  still be canceled.
- "Check again" is for a NAS task whose outcome is unknown. It reads the state of the task and never sends the command again.
- "Session events" lists the results, background completions, warnings and errors of the session, the newest at the end. It keeps the
  last 500 entries; older ones are removed with a note. Progress messages are not recorded. New entries do not move the cursor or the
  selection.
- A completion in the background never moves the focus. It is announced and recorded in the event history.

In progress windows:

- "Cancel transfer" asks the transfer to stop, and "Close preview" closes only the window.
- In the progress window of a package installation or an image download, "Stop in this program" stops only the sending or the
  following. An operation that the NAS has already accepted may go on, and nothing is undone.

### Saving changes

- While a change is being saved, Esc or Cancel interrupts only the waiting. The request may already have reached the NAS and is not sent
  again. The window stays open with your values; it closes only after a successful save.
- When the NAS answers incompletely or unreadably, the program does not fill in default values. A value that is only shown appears as
  unknown or as a dash, and a change that would need the missing value is refused.
- The SMB settings, a shared folder and the automatic updates of packages are read again before a change is sent. If someone else
  changed them after the window read them, nothing is sent; open the window again to see the current values.
- A change made in several steps, such as the SMB settings or the members of a group, reports each step. Applied steps are not undone,
  and a step with an unknown outcome is not sent again. Where a retry is offered ("Retry the remaining changes" for group members,
  "Review and retry the remaining changes" for SMB, "Add to the missing groups" for a new account), it sends only what the NAS has not
  confirmed.
- A confirmation of a change that cannot be undone names the NAS, the account and the address. Over an http:// connection it also says
  that the connection is unencrypted.

### Files saved on this computer

- A file name that ends with a dot or a space is refused, because Windows would save the file under another name. So are the reserved
  device names, such as CON, PRN, AUX, NUL, COM1 or LPT1, with any extension.
- "Windows denied access" usually means missing permissions, a read-only file or an antivirus program. A file in use by another program
  is reported separately: close that program and try again.
- If a download brings a web page instead of the file, it is usually a sign-in page, of the NAS or of a device on the way, such as the
  sign-in page of a public network or a proxy.

## Files (File Station)

- Rename (F2) works on exactly one item. Delete asks before it deletes the items permanently.
- One clipboard serves the NAS and Windows. Copy (Ctrl+C) and Cut (Ctrl+X) put the selected items on the Windows clipboard; nothing is
  sent or deleted yet. Paste (Ctrl+V) in another folder of the NAS copies or moves them on the NAS. Paste in File Explorer, or on the
  desktop, brings them to this computer. Right after Copy or Cut the program says which items Windows cannot receive: a name that
  Windows does not allow, or a path longer than 259 characters counted from the pasted folder.
- Paste (Ctrl+V) in Files also takes the files and folders copied or cut in File Explorer and uploads them into the current folder. After
  Cut, a file is deleted from this computer only when the NAS shows it with the size that was sent and the file did not change here in
  the meantime. A selected folder is deleted only when it ended up empty.
- After Cut in Files and Paste in File Explorer, the originals on the NAS are deleted only when Windows reports the paste as a completed
  move, only the items that arrived whole, and only when the NAS shows them unchanged. Cut items can be pasted once.
- Every paste is an operation of the program (Ctrl+Shift+T) with its progress and result, a paste in File Explorer too. Keep the program
  open until that paste ends, because the files come from the NAS through it. Signing out empties the clipboard if it still holds items
  of the NAS.
- Copy to (Ctrl+Shift+C) and Move to (Ctrl+Shift+X) open "Choose a folder on the NAS". Choose the folder in the list, or type its path,
  such as /data/photos, and press Enter. Pasting items into their own folder, or a folder into itself, is refused before anything is
  sent.
- When items with the same names already exist in the target folder, choose "Keep existing item" or "Replace existing item". If the
  program could check only part of a large folder, a note says so, and the choice then applies also to names it did not find.
- Copy, move, delete, compress and extract run as tasks on the NAS, and they go on when you close the window. The NAS often does not
  report the result of each item, and items processed before a task was stopped stay changed.
- An upload is not sent again after a lost answer. Items that the NAS confirmed before you canceled stay on the NAS.
- An upload skips links, junctions and other reparse points (including cloud placeholder files), files that another program has open,
  and, with "Keep existing item", files whose names already exist. Close the other program and upload those files again.
- "Background tasks" (Ctrl+T) lists the File Station tasks on the NAS: copy or move, delete, compress, extract, size calculation and MD5
  calculation. It has "Stop task", "Clear finished" and Refresh; this window has no F5.
- In the search results, "Go to location" opens the folder of the selected result with the item selected. It needs exactly one selected
  result.
- "Sharing links" lists the links. "URLs of the selected links" shows the address of each selected link, one per line, and "Copy URL"
  copies them. The column Expires shows the date the NAS gives, without a time zone.
- When you create a link with "Set an expiration date", only the date is sent to the NAS, and it must be later than today. The NAS
  decides the time of day.

### Opening files and saving their changes

- Open (Enter) works on one item. A file is downloaded into a folder of its own under %TEMP%\DSMAccess\Opened and opened in the program
  Windows uses for its type; for a type without a program, Windows shows its "Open with" dialog. Download (Ctrl+S) saves the selected
  items on this computer, several items or a folder as one ZIP file.
- Changes you save in that program are uploaded over the file on the NAS a few seconds after the program stops writing. The upload
  appears in the program operations (Ctrl+Shift+T) like any other. A file saved again without changes is not sent.
- Before each upload the program checks that the file on the NAS is still the version it opened. If someone changed, deleted or moved
  it in the meantime, nothing is sent, and "Files opened from the NAS" (Ctrl+E) shows the conflict. "Save to the NAS" there replaces the
  file on the NAS with your copy, after a confirmation.
- A save that the NAS refused is tried again after the next change of the file; "Save to the NAS" tries at once. A save with an unknown
  outcome is never sent again by itself.
- A file that the NAS does not let your account change opens read-only. A file that can run a program or a script, such as .exe, .bat or
  .js, asks before it opens.
- Opening the same file again opens the same copy while it holds changes or while the NAS still has the version it was made from.
  Otherwise a new copy of the current version is downloaded, and the earlier copy stays on the list.
- "Files opened from the NAS" (Ctrl+E) lists the copies of the session with their state. Enter opens a copy again. Delete removes it
  from the list and deletes the copy; a copy with changes the NAS may not have asks first.
- When the session ends, copies without unsaved changes are deleted. If a copy may hold changes the NAS does not have, the program asks
  before it ends the session, and such copies stay in %TEMP%\DSMAccess\Opened.

## System and storage

- The sections are NAS information, Resource monitor, Services (process groups), Processes, Active connections, Open files, Storage
  pools, Volumes, Physical disks and External devices. Only the sections that the NAS offers are listed.
- Values that refresh automatically change in place, without moving the cursor.
- Processes shows the 10 busiest processes. A CPU value over 100% means that the process uses more than one core.
- Active connections has one row per DSM session, with its protocol, so one computer can have several rows. "Disconnect session" can
  disconnect the session of this program, and then you lose the connection to the NAS.
- In Open files, a dash in the Account or Host column means a service of the NAS itself.
- External devices lists USB devices and, when the NAS offers it, eSATA devices. "Eject device" ejects the selected one.

## NAS administration

The sections are User accounts, Groups and membership, Shared folders and permissions, File services, System logs, IP address blocking
and DSM update.

### User accounts

- Every account belongs to the users group; the NAS does not allow that to be changed.
- Edit changes the email address, the description and the password. An empty "New password" keeps the current password.
- Deleting an account can make its home folder inaccessible.
- "Generate a password" creates a password of 16 characters, or of the NAS minimum if that is longer, up to 256. It leaves out characters
  that look alike (l, I, O, 0 and 1). If the password rules of the NAS cannot be read, it uses lower and upper case letters, digits and
  special characters.
- "Password never expires": when it is not checked, the program does not send this setting, and the password policy of the NAS applies.
  The program does not read that policy.
- If the answer to a new account is lost, the program reads the account list again. It never creates the account twice, "Add to the
  missing groups" sends only the missing memberships, and the values you typed stay in the window.

### Groups and membership

- "Members" reads the members of the group again before it opens. If they could not be read, the Members column says so.
- "Members" is not available for the users group, which every account belongs to.

### Shared folders and permissions

- The encryption key is set when the folder is created. It must have at least 8 characters, and the folder cannot be unlocked without
  it.
- "Disable listing", "Disable modification" and "Disable file download" are the advanced share permissions of DSM. They are set when
  you edit a folder; the window for a new folder does not offer them.
- "Folder size limit" offers "No limit", which removes an existing limit, and "Limit given below", a whole number in MB, GB or TB. The
  limit is stored exactly in megabytes (1 GB = 1024 MB). "Unchanged, the NAS reported no limit" leaves it alone.
- "Unreadable values" names the fields whose values the NAS did not report clearly. They are shown as off and are not sent unless you
  change them.

The permissions window:

- "No access", "Read/write", "Read only" and "Default" apply to the selected rows. "Default" removes the explicit right, so only the
  rights inherited from groups remain.
- Nothing is sent until you press Save.
- "Effective on the NAS" shows the state last read from the NAS, not the result of unsaved changes; edited rows say "(before the
  change)". The rights are read again after saving. Rows that someone else changed in the meantime are not sent.

### File services

- Each of the four services has "Enable service" or "Disable service". SMB also has "SMB settings" (Enter).
- The SMB settings are saved in two steps: the basic settings (the service, the workgroup, previous versions, hiding folders and the
  transfer log), then "Advanced settings", whose 29 fields are sent together.
- "Log SMB transfers" records every file operation in the SMB log. "Hide the folders a user cannot open" shows a folder only to the
  accounts that have access to it.
- A change that weakens the protection of SMB, such as a lower minimum protocol, opens "Weaker SMB protection" with a list of what it
  weakens. Enter and Esc send nothing, and the settings window opens again with your changes; "Apply anyway" sends them. According to
  DSM, "Local master browser" also disables drive hibernation and enables the guest account without a password.
- Requiring SMB encryption cuts off clients that do not support it, so the program asks you to press Keep a second time.

### System logs

- "Search the log" searches the whole log on the NAS when you press Enter.
- Level filters only the entries already loaded, which arrive 1000 at a time.
- Export saves the whole log as CSV or HTML, not only the entries shown.

### IP address blocking

- "Add address" blocks an address for the given number of days, from 0 to 2000; 0 blocks it permanently.
- After Unblock, automatic blocking may block the address again.

### DSM update

The main rules of a DSM update are in [README.md](../README.md): it cannot be undone or interrupted, the NAS is unavailable while it
installs, and the program sends the install command once.

- The update comes either from "Check for an online update" and "Download the update to the NAS", or from a file chosen with "Choose a
  .pat file" and checked by the NAS after "Send to the NAS and check".
- If DSM answers with code 103, it does not let the program download the update; download it in DSM. If DSM has already downloaded an
  update, the program says so and asks you to install it from the update settings in the DSM Control Panel.
- The program reads the whole result of the DSM pre-check before it allows the installation. If it cannot read the result completely,
  installation from the program is blocked; install the update from the update settings in the DSM Control Panel. "Check again with
  DSM" reads the result again without sending the file again.
- "Install this update?" lists the consequences, including the installed version and the source of the update. Check "I have read the
  consequences", then press "Install and restart".
- "Stop following" stops checking the NAS; the installation goes on. "Check the update result" later reads the DSM version and the state
  of the NAS; it never sends the install command again. "Pause view refresh" pauses only the displayed text; the following goes on.
- A NAS that answers again has not necessarily been updated. The result is confirmed only by the DSM version read after the restart.
  DSM ends the sessions when it restarts. When you sign in to the same NAS again without closing the program, the version is checked
  automatically. An account that may not read the DSM version (code 105) cannot confirm the update.
- No DSM answer gives the version inside a .pat file. After the restart, the program reports the version of the NAS without confirming
  that it is the version from the file.
- The program tries to reach the NAS every 15 to 60 seconds, waits up to 20 minutes for the restart and stops following after 60
  minutes. DSM may accept requests only a few minutes after the restart. A download by the NAS is followed until it shows no progress
  for 15 minutes, or for at most 3 hours; the download itself is not stopped.
- If the certificate is refused after the update, DSM may have created a new certificate during the update. The following stops, and
  the version is checked after the next sign-in.
- When you close the window while the update is followed, the following goes on in the background. Its state is in the Session status
  box and in the DSM update section, and the result is announced and recorded in the event history.
- Closing the window while a file is being sent, the NAS is downloading or the pre-check runs asks first. It stops the sending and the
  following of the download; the download on the NAS goes on.

## Package Center

The window has two tabs, Installed and Package catalog. Every list takes one package at a time, and Enter opens Details.

- Refresh on the Package catalog tab asks DSM to load the catalog again. An account without administrator rights cannot see the
  catalog.
- A catalog package is installed with "Install and start" or "Install without starting".
- Required packages are installed and started first. The installation plan lists exactly the steps sent to the NAS, in that order. Each
  step is sent once. If a step fails, the packages installed before it stay installed, and the steps after it are not started.
- A package from a third-party source is published by its publisher, and Synology does not verify it. Adding a source in "Package
  sources" does not install anything.
- The program asks DSM to check the code signature of every package, and DSM may refuse an unsigned one. "Skip the signature check" is
  offered only for packages from third-party sources and for an SPK file. The consent covers one operation and only the packages listed;
  Synology packages in the same plan are still checked. The MD5 checksum from the catalog detects a damaged download; it does not prove
  where the file came from.
- If DSM refuses a package while the check is requested, the program does not assume that the package is unsigned and repeats nothing.
- "Install from an SPK file" uploads the file first. Skipping the signature check is then a separate confirmation, and if you cancel, the
  uploaded file is removed from the NAS.
- Update downloads, installs and starts the package again, which can take several minutes.
- "Update all" updates the packages that have a newer version in the Synology catalog, one at a time, each exactly to the version listed.
  A package that needs additional packages is skipped; update it on its own. A failure does not stop the other packages.
- The confirmation of Uninstall says that the data of the package in shared folders may stay. If DSM asks questions before
  uninstalling, only the answers that DSM marked as default are preselected, and the program sends exactly the answers shown; options
  you did not choose are sent as "no". Uninstalling starts only after a second confirmation. If DSM draws the questions with its own
  code, the program does not uninstall the package; use DSM.
- The program refuses a plan it cannot carry out exactly: for example when a required package has several catalog entries, when an
  installed package would have to change, or when the state of a package changed in the meantime. If DSM has prepared a different file
  for the same package, another installation of it is usually running in DSM; finish it there first.
- A package marked "No longer supported" cannot be repaired. Uninstall it or look for a version for your DSM.
- In the catalog, a dash in the Installed version column means that the package is not installed.
- "Stop in this program" during an installation from the catalog stops the following. If the package is still downloading, the
  download may go on on the NAS, but the package is not installed.

Package Center settings:

- Every change is saved at once.
- Automatic updates are off, for important versions, for the latest versions, or set package by package. "Automatic update" in the
  context menu of a package sets that package and switches the mode to "Package by package".
- "Show beta versions" switches the update channel between beta and stable versions.

## Container Manager

The tabs depend on what the NAS offers: Containers, Compose projects, Images, Registries, Networks and Log.

### Containers

- "Force stop" stops a running container at once, without time to finish its work. "Reset" recreates the container from its settings
  and leaves it stopped; data inside the container outside the mounted folders is lost. Delete keeps the data in mounted folders.
- "Duplicate" creates a stopped copy; Docker chooses its NAS ports, so they do not collide with the original.
- "Export settings" saves the settings of the container as a file in a folder on the NAS.
- Settings changes the name, "Limit memory" (in MB) and "Restart automatically".
- A new container is created from an image that is already on the NAS. An empty Command uses the command of the image. NAS port 0 lets
  Docker choose the port when the container starts, and a NAS port can be published only once for each protocol. The path in the
  container must be absolute. A variable name with spaces at the start or end is refused, not trimmed.
- "Hide the value" for an environment variable turns the field into a password field, so the screen reader does not read the
  characters. The NAS receives the same value. The option is off by default.
- "Restart automatically" restarts the container after it stops and after the NAS restarts.

### The terminal

- Terminal opens a shell (/bin/sh) in the selected running container. Enter runs the command, and its output is added to "Command
  history and output".
- With the cursor at the end of the history, new lines are followed. Anywhere else, the cursor, the selection and the visible part do not
  move.
- "Pause view refresh" pauses only the history; the output is still collected, up to 2000 lines.
- If the program could not confirm that echo is off, commands may appear twice in the output.
- Closing the window asks the NAS to end the terminal session. Processes running in the background in the container may go on.
- DSM accepts a terminal only from an address it regards as its own; connect with the address you use in the browser.
- The terminal has no certificate question of its own. If the certificate is refused, close the terminal, refresh the container list
  (F5) and accept the certificate there.

### Projects, images, registries, networks and the log

- "Start (up)" starts a Compose project, "Rebuild (build)" rebuilds its containers from the compose file, and "Clean (down)" stops and
  removes its containers but keeps the compose file and the folder. Details shows the project information and the compose file.
- In Details, Save writes the compose file without rebuilding, and "Save and rebuild" writes it and rebuilds the project.
- A new project overwrites a compose file already in its folder with the text of the editor, unless you choose "Use the existing file".
  A file from your computer must be in UTF-8.
- "Download an image" downloads from the active registry; an empty tag means latest. Update downloads the newer version of the selected
  image; containers keep the old version until they are recreated. Stopping the progress window only ends the following.
- "Search for an image" searches the active registry. If the registry has no search, download the image by name on the Images tab.
- Image export and import use the folder /docker by default.
- The program never shows the password of a registry. An empty password when editing keeps the current one.
- A network with manual IPv4 addressing needs a subnet and an IP range in CIDR notation, and a gateway address; the range and the
  gateway must lie inside the subnet. "Manage containers" chooses the containers connected to the selected network.
- The Log tab searches on the NAS and shows at most 1000 events. Export and "Clear the log" apply to the whole log of all containers.

## Download Station

- "Add download" accepts a file address or a magnet link; "Add torrent file" uploads a .torrent file from this computer. An empty
  "Destination folder" uses the default folder of Download Station.
- "Pause download" and "Resume download" skip the selected downloads they do not apply to, and the status says how many were skipped.
- Remove asks first and deletes all selected downloads from Download Station; files already downloaded stay. "Remove and mark as
  completed" is the other choice in that question.

## USB Copy

- The main buttons are Run, "Stop copy", "Task settings" and "Create task". The other commands, such as "File filter", Log and "Delete
  task", are in the Actions menu.
- A task cannot be edited while it is waiting, copying or being canceled.
- "Create task" offers three directions: "Import data from a USB device", "Export data to a USB device" and "Import photos and videos".
- A task name has 1 to 64 characters. In Multi-versioned mode a task keeps 1 to 65,535 versions (256 by default). The task log keeps 5 to
  100,000 entries.
- A Mirror task deletes from the destination the files that are no longer in the source, and "Delete source files after copying"
  deletes the source files once they are copied. Such a task asks before it runs. If the program does not recognize the copy mode or
  this setting, it asks you to check the task in DSM first.
- The settings editor saves all fields of a task at once. A task with a setting that the program does not recognize therefore opens no
  editor; change it in DSM.
- "Delete task" deletes the task with its settings and history. The default task cannot be deleted.
- The reference date of a schedule is written as YYYY/MM/DD.
- "Include other file types" covers every type outside the Audio, Video, Image and Document categories.
- "Repository volume" holds the USB Copy database and the versions. While it is being moved, USB Copy may be unavailable.

## Hyper Backup

- "Cancel backup" leaves a partial version, marked as canceled.
- A run is reported as successful only when the NAS recorded a successful version. The "Last run" column covers runs observed in this
  session.
- Versions lists the versions of the selected task, and "Browse and restore" opens one of them.
- "Restore to" copies the selected item into a folder you choose; the originals stay. "Restore to original location" puts it back where it
  was.
- "Download file" (Ctrl+Shift+D) saves a file from the backup on this computer. Folders and damaged files cannot be downloaded.

## Virtual Machine Manager

- "Shut down (ACPI)" asks the operating system of the machine to shut down. Restart does the same, waits up to 3 minutes for the machine
  to stop and starts it again; if it does not stop, use "Force off".
- "Force off" powers the machine off without shutting down its operating system, so data may be lost.
- Code 402 when loading the list usually means that Virtual Machine Manager has not finished its first start; open it in DSM.

## Surveillance Station

- "Start recording" and "Stop recording" control a manual recording of the selected camera.
- A disabled camera stops recording and stays unavailable until you enable it again.
- Snapshot (Enter) shows the current image of one selected camera.
