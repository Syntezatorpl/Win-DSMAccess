# Translating DSM Access for Windows

Every text of the program that the user can see or hear is in a language file, one file per language, in
[DsmAccess.WinForms/Languages](DsmAccess.WinForms/Languages):

- `en.ini`: English, the reference for every translation.
- `pl.ini`: Polish.

A translation is a copy of `en.ini` with the texts translated. You do not need to build the program to write or try one.

## How the program uses the files

- The files of the repository are built into `dsm-access.dll`, so the program never runs without them and a release needs no extra
  files.
- A folder named `Languages` next to `dsm-access.exe` can hold more files, each named after its language: `de.ini`, `pt-BR.ini`. A file
  with a new language adds that language to the "Interface language" list. A file with the code of a built-in language (`pl.ini`)
  replaces only the texts it contains. The program reads the folder when it starts.
- English is the reference. A text of another file is used only when `en.ini` has the same key, the text is not empty and it has exactly
  the placeholders of the English text. Otherwise the English text is shown. An incomplete translation therefore works: what is not
  translated yet appears in English, and a mistake in one text never shows a placeholder or an empty field.
- "Automatic (system language)" chooses the language of the Windows display language: first the exact culture (`pt-BR`), then the
  language (`pt`), otherwise English.
- The list shows Polski and English first, then the other languages by name.
- Dates written with month or weekday names use the culture of the language (`Culture` in the file); numbers and dates written only with
  digits keep the Windows regional format.

## The format

```ini
; A comment. The file is UTF-8.
[Language]
Code=de
Name=Deutsch
Culture=de-DE

[General]
LoginTitle=DSM Access – Anmeldung
ProfileDeleted=Profil „{name}“ gelöscht.
DeleteProfile=Profil &löschen
```

- `[Language]` describes the file: `Code` is the language code and must equal the file name (`de` for `de.ini`); `Name` is the name of
  the language in that language, as the list shows it; `Culture` is the culture used for month and weekday names (`de-DE`). A file
  without a valid `Code` that matches its name, or without a `Name`, is ignored.
- Every other line is `Key=Text`. Translate only the text after the first `=`. Keys and section names stay as in `en.ini`; the sections
  only group the texts, and every key appears once in the file.
- `{name}` is a value the program inserts, such as a file name or a number. Keep every placeholder of the English text, spelled the same;
  its place in the sentence can change. `{name:format}` also gives the number format (`{count:N0}`). `{{` and `}}` are braces.
- `&` marks the access key: the next letter is underlined and Alt with that letter chooses the command. Keep one `&` where the English
  text has one, and none where it has none, and choose a letter that no other command of the same window, tab page or section uses.
- `\n` is a line break. A line that ends with `\` continues on the next line, whose leading spaces are left out. `\s` is a space at the
  start or the end of a text, which would otherwise be lost. `\\` is a backslash.
- Lines that start with `;` or `#` are comments, and empty lines are ignored.

## Adding a language

1. Copy `en.ini` and name the copy after the language: the lowercase ISO 639 code (`de`, `fr`), with a region where it matters
   (`pt-BR`).
2. In `[Language]`, set `Code` to the same code, `Name` to the name of the language in that language and `Culture` to its culture.
3. Translate the texts. Keep the keys, the placeholders and the access keys as described above. Use one term for one thing, and write
   short messages: a result first, then what to do.
4. Try it without building: create the folder `Languages` next to `dsm-access.exe` (for an installed program,
   `%LOCALAPPDATA%\Programs\DSM Access\Languages`), copy the file there, start the program and choose the language under "Interface
   language" in the sign-in window or in the program settings (Ctrl+comma in the module list), then restart the program. A text that
   still appears in English has a misspelled key, a missing or extra placeholder, or is not translated yet. The installer neither adds
   nor removes files in this folder.
5. To include the language in the program, add the file to `DsmAccess.WinForms/Languages`, build and run the tests (see
   [BUILD.md](BUILD.md)), and open a pull request. The tests check every built-in file: it reads without a problem, its keys and
   placeholders are those of `en.ini`, and the access keys of every window are unique in it.

Updating a translation works the same way: compare it with the current `en.ini`, add the new keys and remove the ones `en.ini` no longer
has.

## The installer

The installer has its own, short language files: `installer/Languages/en.isl` and `pl.isl`, with the texts that Inno Setup does not
provide itself. To translate the installer, copy `en.isl`, translate the texts after `=` (keep `%1`, a value Setup inserts, and `%n`, a
line break), save the file as UTF-8 with a BOM, and add a line to the `[Languages]` section of `installer/DsmAccess.iss` that names the
standard messages of Inno Setup for the language and the new file, for example:

```ini
Name: "german"; MessagesFile: "compiler:Languages\German.isl,Languages\de.isl"
```

Building the installer is described in [BUILD.md](BUILD.md), "Installer".

## Changing or adding a text in the code

- The `Strings` class of DsmAccess.WinForms (`Strings*.cs`) gives each text a property or a method that reads it by its key:
  `L("LoginTitle")`, or with values `L("ProfileDeleted", ("name", name))`. A value is formatted as C# string interpolation formats it
  (the current culture; the format after the colon of the placeholder).
- A new text goes into `en.ini` and `pl.ini`, in the section of its window or module. Both files must be complete. Other languages may
  lack it; they show the English text until it is translated.
- `LanguageFilesTests` fails when the code reads a key that `en.ini` does not have, passes values whose names are not exactly the
  placeholders of the English text, or when `en.ini` has a text the code does not read; when `pl.ini` lacks a text; and when a built-in
  file has a key that `en.ini` does not have or a text with other placeholders.
- When you remove or rename a key, remove or rename it in every file of `DsmAccess.WinForms/Languages`.
