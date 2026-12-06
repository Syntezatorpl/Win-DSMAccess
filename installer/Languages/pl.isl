; The texts of the installer of DSM Access for Windows that Inno Setup does not provide itself, in Polish.
;
; DsmAccess.iss reads this file after the standard messages of the language ([Languages], MessagesFile). A new language of the
; installer is a copy of en.isl with the texts translated and one line in [Languages] that names the standard messages of Inno Setup
; for that language (compiler:Languages\<Language>.isl) and this file. %1 is a value Setup inserts, %n a line break.
; The file is UTF-8 with a BOM; without the BOM, Inno Setup would read it in the ANSI code page.

[CustomMessages]
RuntimeGroup=Środowisko .NET Desktop Runtime 10.0 dla x64, wymagane przez program, nie zostało znalezione na tym komputerze:
InstallRuntimeTask=Pobierz je od firmy Microsoft i zainstaluj (Windows poprosi o uprawnienia administratora)
RuntimeDownloadCaption=Pobieranie środowiska .NET Desktop Runtime
RuntimeDownloadDescription=Instalator pobiera od firmy Microsoft środowisko .NET Desktop Runtime 10.0 dla x64.
RuntimeDownloadFailed=Nie udało się pobrać środowiska .NET Desktop Runtime: %1%n%nDSM Access zostanie zainstalowany bez niego. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
RuntimeSignatureInvalid=Pobrany plik nie jest instalatorem podpisanym przez firmę Microsoft, więc instalator go nie uruchomił.%n%nDSM Access zostanie zainstalowany bez środowiska .NET Desktop Runtime. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
RuntimeInstalling=Instalowanie środowiska .NET Desktop Runtime 10.0...
RuntimeInstallFailed=Środowisko .NET Desktop Runtime 10.0 nadal nie jest zainstalowane. Być może instalację anulowano albo nie przyznano uprawnień administratora.%n%nDSM Access jest zainstalowany, ale nie uruchomi się, dopóki środowisko nie zostanie zainstalowane. Na końcu instalator zaproponuje otwarcie strony pobierania .NET.
OpenRuntimePage=Otwórz stronę pobierania .NET 10.0 (wybierz .NET Desktop Runtime dla Windows x64)
