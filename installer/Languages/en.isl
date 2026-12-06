; The texts of the installer of DSM Access for Windows that Inno Setup does not provide itself, in English.
;
; DsmAccess.iss reads this file after the standard messages of the language ([Languages], MessagesFile). A new language of the
; installer is a copy of en.isl with the texts translated and one line in [Languages] that names the standard messages of Inno Setup
; for that language (compiler:Languages\<Language>.isl) and this file. %1 is a value Setup inserts, %n a line break.
; The file is UTF-8 with a BOM; without the BOM, Inno Setup would read it in the ANSI code page.

[CustomMessages]
RuntimeGroup=.NET Desktop Runtime 10.0 for x64, required by the program and not found on this computer:
InstallRuntimeTask=Download it from Microsoft and install it (Windows asks for administrator rights)
RuntimeDownloadCaption=Downloading the .NET Desktop Runtime
RuntimeDownloadDescription=Setup is downloading the .NET Desktop Runtime 10.0 for x64 from Microsoft.
RuntimeDownloadFailed=The .NET Desktop Runtime could not be downloaded: %1%n%nDSM Access will be installed without it. At the end, Setup offers to open the .NET download page.
RuntimeSignatureInvalid=The downloaded file is not an installer signed by Microsoft, so Setup did not run it.%n%nDSM Access will be installed without the .NET Desktop Runtime. At the end, Setup offers to open the .NET download page.
RuntimeInstalling=Installing the .NET Desktop Runtime 10.0...
RuntimeInstallFailed=The .NET Desktop Runtime 10.0 is still not installed. The installation may have been canceled, or administrator rights were not granted.%n%nDSM Access is installed, but it will not start until the runtime is installed. At the end, Setup offers to open the .NET download page.
OpenRuntimePage=Open the .NET 10.0 download page (choose the .NET Desktop Runtime for Windows x64)
