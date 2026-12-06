## What changes for the user

Describe the change in one or two sentences. Link the issue if there is one.

## How it was checked

- [ ] The build has no warnings.
- [ ] `dotnet test --filter "Category!=UI"` passes.
- [ ] No passwords, session IDs, device tokens, QuickConnect IDs or real NAS addresses are in the code, the tests or this description.

For a change to a window, a text or a shortcut:

- [ ] Every new or changed text is in `en.ini` and `pl.ini` (`DsmAccess.WinForms/Languages`, see TRANSLATING.md).
- [ ] The change was tried with the keyboard alone and with a screen reader. Screen reader and version:
- [ ] `docs/KEYBOARD.md` and `docs/USER-GUIDE.md` and their Polish versions are updated, if a shortcut or the behavior of a module changed.

The accessibility rules are in [CONTRIBUTING.md](https://github.com/Syntezatorpl/Win-DSMAccess/blob/main/CONTRIBUTING.md).
