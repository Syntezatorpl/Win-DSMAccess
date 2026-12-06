# Keyboard shortcuts

[Polska wersja tego pliku](KEYBOARD.pl.md)

This is a list of the keyboard shortcuts of DSM Access for Windows, window by window. Command names are given as they appear in the
English interface. How the modules work is described in [USER-GUIDE.md](USER-GUIDE.md), and the basics of using the program with a
screen reader are in [README.md](../README.md).

In the module list and in every module window, F1 shows the shortcuts of that window.

## In every window

- Tab and Shift+Tab: next and previous control.
- Alt and an underlined letter: the field or button with that letter. Screen readers announce the letter with the name of the control.
- Enter: the default button of the window. In a list, Enter runs the command for the selected row where the window has one; the windows
  below say which.
- Esc: Close or Cancel.
- In a confirmation of a change that cannot be undone, Enter and Esc both choose Cancel or No.
- Shift+F10 or the Applications key: the context menu of a list, with the commands for the selected rows.

## Lists

- Arrow keys, Home, End, Page Up and Page Down: move in the list.
- In lists where several rows can be selected, Shift with the arrow keys extends the selection.
- Shift+F10, then "Sort by": the column to sort by, "Ascending" or "Descending", "Loaded order" (no sorting), "Sort again" and
  "Keep sorted". The header of the sorted column says the direction. In windows with an Actions menu, "Sort by" is in that menu too.
- Without "Keep sorted", an automatic refresh does not move the rows.

## Sign-in window

- Enter: Sign in.
- Esc: Close. While a sign-in is running, the first Esc cancels it, including the wait for approval in Secure SignIn; the next Esc
  closes the window.

## Module list

- Arrow keys, Home and End: choose a module.
- Enter: Open.
- Alt or F10: the menu bar with the File, Operations and Help menus.
- Ctrl+comma: Program settings (File menu).
- Ctrl+Shift+T: Operation list (Operations menu).
- F1: Keyboard shortcuts (Help menu).
- Esc or Alt+F4: Exit. Closes the program and signs out, unless "Keep me signed in after closing" was chosen. If operations are still
  running, the program asks first.

## Keys of every module window

- F1: Keyboard shortcuts.
- Ctrl+Shift+T: Program operation list, with the operations and the event history of this session. It works wherever the focus is in
  the module window.
- F5: Refresh, in Files, System and storage, Package Center, Container Manager, Download Station, USB Copy, Hyper Backup, Virtual
  Machine Manager and Surveillance Station. In NAS administration, use the Refresh button or press Enter outside a list.
- Esc: Close.

## Download Station, USB Copy, Hyper Backup, Virtual Machine Manager and Surveillance Station

These five windows share one layout: a search box, the list, the Selection box, the status box and a row of buttons.

- Alt or F10: the Actions menu. It holds every command of the window, then "Sort by", Refresh, "Pause refresh", "Program operation
  list", "Keyboard shortcuts" and Close.
- Shift+F10: the commands of the window for the selected rows.
- Enter outside the list: Refresh.

### Download Station

- Ctrl+Shift+N: Add download.
- Delete: Remove. The program asks first.
- "Add torrent file" is in the Actions menu and the context menu.

### USB Copy

- Ctrl+Shift+N: Create task.
- Enter on a task: Task settings.
- In the File filter window: Enter in "New rule" adds the rule (the same as "Add rule"), and Delete in "Added rules" removes the selected
  rule.
- In the USB Copy log window: Enter in "Search log" is the same as "Apply filter".

### Hyper Backup

- Enter on a task: Versions.
- In the Versions window: Ctrl+Tab switches between the Versions and Destination tabs, and Enter on a version is "Browse and restore".
- In the window of a backup version:
  - Enter opens a folder or downloads a file.
  - Backspace: Enclosing folder.
  - Ctrl+Shift+D: Download file.

### Virtual Machine Manager

- Enter on a virtual machine: Information.

### Surveillance Station

- Enter on a camera: Snapshot.

## Files (File Station)

The menu bar has the Actions, Navigate and Tools menus. The context menu of the list (Shift+F10) offers Open and the commands for the
selected items, Download among them.

Moving around:

- Enter: Open. Opens a folder, or opens a file in the program Windows uses for its type. Changes saved in that program are uploaded to
  the NAS.
- Backspace: Parent folder.
- F5: Refresh.
- Alt+Page Up and Alt+Page Down: Previous page and Next page of a long folder.

Selecting:

- Ctrl+A: selects everything on this page of the list.
- Ctrl+Space: selects or deselects the current item.
- Shift with the arrow keys: extends the selection.

Changing:

- Ctrl+S: Download. Saves the selected items on this computer; several items or a folder are downloaded as one ZIP file.
- F2: Rename.
- Delete: Delete. The program asks first.
- F2, Delete, Ctrl+C and Ctrl+X work only when the focus is in the list.
- Ctrl+N: New folder.
- Ctrl+O: Upload files. Ctrl+Shift+O: Upload folder.
- Ctrl+C: Copy. Ctrl+X: Cut. The selected items go on the Windows clipboard. Paste them into another folder of the NAS, or in File
  Explorer.
- Ctrl+V: Paste, into the current folder. Items copied or cut on the NAS are copied or moved on the NAS. Files copied or cut in File
  Explorer are uploaded; after Cut they are moved.
- Ctrl+Shift+C: Copy to. Ctrl+Shift+X: Move to. Both open "Choose a folder on the NAS", where you pick the folder or type its path.
- Ctrl+Shift+Z: Create ZIP archive. Ctrl+Shift+E: Extract archive.

Tools:

- Alt+Enter: Properties.
- Ctrl+F: Search, in the current folder.
- Ctrl+D: Add current folder to favorites. Ctrl+Shift+D: Remove current folder from favorites.
- Ctrl+B: Favorites.
- Ctrl+E: Files opened from the NAS.
- Ctrl+L: Create sharing link. Ctrl+Shift+L: Sharing links.
- Ctrl+T: Background tasks, the File Station tasks running on the NAS.
- Ctrl+Shift+T: Program operations.

In the windows opened from Files:

- Search results: Enter on a result is "Go to location".
- Favorites: Enter is "Go to", and Delete is "Remove from favorites".
- Sharing links: Delete deletes the selected links.
- Choose a folder on the NAS: Enter in the list opens the selected folder. In "Folder path" you can type a path such as /data/photos:
  Enter chooses that folder, and "Go to" only opens it.
- Files opened from the NAS: Enter is "Open again", and Delete is "Remove from list".

## System and storage

- Section box: the Up and Down arrow keys change the section, and Tab moves to its content.
- F5: Refresh.
- Enter outside the list: Refresh.
- Delete in the Active connections section: Disconnect session.
- Delete in the External devices section: Eject device.

## NAS administration

- Section box: the Up and Down arrow keys change the section, and Tab moves to its content.
- Enter outside a list: Refresh, for the current section.
- User accounts: Delete on an account is Delete.
- Groups and membership: Delete on a group is Delete.
- Shared folders and permissions: Enter on a folder is Edit, and Delete is Delete.
- File services: Enter on SMB is "SMB settings".
- System logs: Enter in "Search the log" starts the search.
- IP address blocking: Delete on an address is Unblock.

## Package Center

- Ctrl+Tab: switches between the Installed and Package catalog tabs.
- F5: Refresh.
- Enter on a package: Details.
- In the Package sources window: Enter on a source is Edit.

## Container Manager

- Ctrl+Tab and Ctrl+Shift+Tab: next and previous tab (Containers, Compose projects, Images, Registries, Networks and Log).
- F5: refreshes the current tab.
- Containers: Enter on a container is Details.
- Compose projects: Enter on a project is Details.
- Registries: Enter on a registry is Edit.
- Log: Enter in "Search" starts the search on the NAS at once.
- Container details: Ctrl+Tab switches between the tabs.

Container terminal:

- Enter in "Command": Run.
- Ctrl+Break in "Command": the same as the "Stop command (Ctrl+C)" button, which sends Ctrl+C to the command running in the container.
- Ctrl+C copies selected text, as in any text box.

## Program operations

The window opens with Ctrl+Shift+T from the module list or from any module window.

- Enter: Show preview of the selected operation.
- Esc: Close.
