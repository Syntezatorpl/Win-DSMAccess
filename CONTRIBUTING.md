# Contributing

Thank you for helping with DSM Access for Windows. Most people who use it work with a screen reader and the keyboard alone, so every change
must keep the program fully usable that way. How the code is organized is described in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

Everyone who takes part in this project is expected to follow the [code of conduct](CODE_OF_CONDUCT.md), which also says how to report
a violation.

## Reporting bugs and suggestions

Open an issue on GitHub; there is a form for a bug report and one for a suggestion. Security problems go through a private report
instead; see [SECURITY.md](SECURITY.md).

The bug report form asks for:

- The program version: the release you downloaded, or "Product version" on the Details tab of the properties of `dsm-access.exe`.
- Your screen reader (NVDA, JAWS, Narrator or another) and its version, or that you do not use one.
- Your Windows version.
- Your DSM version.
- What you did, what you expected and what happened. Quote the exact message, or what the screen reader said.

Do not include passwords, session IDs, device tokens, QuickConnect IDs or other details of your network.

## Building and testing

[BUILD.md](BUILD.md) describes the SDK, the build, the tests and the release package. GitHub builds every pull request and runs the tests
that need no desktop session. Before you open a pull request:

- The build has no warnings.
- `dotnet test --filter "Category!=UI"` passes.
- If you changed a window, run the UI tests in an isolated session if you can, and try the change with a screen reader. Say in the pull
  request what you checked and with which screen reader.

## Accessibility of user interface changes

- Use Windows Forms with standard controls. No custom drawing (`OwnerDraw`), no WPF, WebView2, Electron or third-party UI libraries.
- Every interactive control has an `AccessibleName`: the text of its label without the `&` and the colon. Add an `AccessibleDescription`
  only where the control cannot be used correctly without it, and keep it to one short sentence.
- Every input field has a `Label` before it, with `UseMnemonic = true` and the `TabIndex` directly before the field.
- The Tab order follows the visual order, top to bottom and left to right. Interactive controls have `TabStop = true`; labels and
  decorative text have `TabStop = false`.
- Every window and dialog has an `AcceptButton` (Enter) and a `CancelButton` (Esc). In a confirmation of a change that cannot be undone,
  Enter and Esc choose Cancel or No.
- Lists and tables use `ListView` with `View = View.Details`, `FullRowSelect = true`, `HideSelection = false` and column headers.
- Read-only text of more than one line (logs, certificate fingerprints, terminal output) goes in a read-only `TextBox` with
  `Multiline = true`, `ReadOnly = true`, `TabStop = true` and a vertical scroll bar, so it can be read with the arrow keys and copied.
- Access keys (`&`) are unique in each window, tab page and section. `AccessKeyTests` checks this in every built-in language.
- A view that refreshes on its own has a "Pause refresh" button ("Wstrzymaj odświeżanie"). A view where only the display pauses while the
  work goes on uses "Pause view refresh" ("Wstrzymaj odświeżanie widoku"). A pause never cancels an operation.
- A refresh does not move the focus, the selection or the reading position.
- Messages are short. A result comes first; an error says what happened and what to do.

## Texts and languages

- Every text the user can see or hear is in the language files `DsmAccess.WinForms/Languages/<code>.ini`, one per language, and is read
  by a member of the `Strings` class (`Strings*.cs`): `L("Key")`, or `L("Key", ("name", value))` for a text with placeholders. This
  covers window titles, labels, buttons, menus, column headers, messages and accessible names. Do not put literal text in a window.
- A new or changed text goes into both `en.ini` and `pl.ini`. [TRANSLATING.md](TRANSLATING.md) describes the format, how the program
  uses the files and how to add a language.
- Write natural, correct Polish and English, and use one term for one thing in each language.
- Many tests check texts. When you change a text, update the tests in the same change.
- When you change a shortcut or the behavior of a module, update [docs/KEYBOARD.md](docs/KEYBOARD.md) and
  [docs/USER-GUIDE.md](docs/USER-GUIDE.md) and their Polish versions in the same change.
- Code identifiers, comments and file names are in English.

## Code style

- Follow [.editorconfig](.editorconfig): UTF-8, LF line endings, four spaces, file-scoped namespaces, braces on their own line and always
  used, `var`, `is null`, private fields `_camelCase`, constants and static read-only fields in PascalCase.
- Nullable reference types are on. DsmAccess.Core and DsmAccess.WinForms treat warnings as errors.
- Comments explain why the code does something, not the history of a change.
- Keep a pull request to one topic, and describe what changes for the user.

## License

By contributing you agree that your contribution is licensed under the MIT License of this project; see [LICENSE](LICENSE).
