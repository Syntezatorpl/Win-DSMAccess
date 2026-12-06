# DSM Access for Windows

[English version of this file](README.md)

DSM Access for Windows to program do zarządzania NAS-em Synology z Windows przy użyciu czytnika ekranu i samej klawiatury. Interfejs
webowy DSM jest trudny w obsłudze z czytnikiem ekranu; ten program udostępnia te same codzienne czynności w zwykłych oknach Windows, w
których każda kontrolka ma nazwę, kolejność pól pod klawiszem Tab jest logiczna, a wczytywanie, wyniki i błędy są ogłaszane.

Jest to port na platformę Windows programu [DSM Access](https://github.com/math65/dsmaccess) dla macOS autorstwa Mathieu Martina. Port jest
napisany w C# z użyciem Windows Forms i projektowany z myślą o użytkownikach czytników ekranu. Interfejs jest po polsku i po angielsku.

Program nie jest powiązany z firmą Synology Inc. ani przez nią wspierany. Synology, DSM i nazwy pakietów Synology są znakami towarowymi
Synology Inc.

## Możliwości aplikacji

Po zalogowaniu program pokazuje listę modułów, które udostępnia NAS. Jedna pozycja otwiera jedno okno. Moduł pojawia się tylko wtedy,
gdy na serwerze jest zainstalowany odpowiedni pakiet DSM, a zalogowane konto może z niego korzystać.

- System i pamięć masowa: informacje o NAS-ie, monitor zasobów w czasie rzeczywistym (procesor, pamięć, sieć, dyski), usługi, procesy,
  aktywne połączenia, otwarte pliki, pule pamięci masowej, wolumeny, dyski fizyczne oraz urządzenia zewnętrzne USB i eSATA.
- Pliki (File Station): przeglądanie folderów, otwieranie pliku w jego programie w Windows z wysyłaniem zapisanych zmian z powrotem na
  NAS, pobieranie plików (kilka zaznaczonych elementów jako jeden ZIP), wysyłanie plików i folderów, tworzenie, zmiana nazwy i usuwanie,
  kopiowanie i przenoszenie na NAS-ie, wyszukiwanie, właściwości, ulubione, archiwa ZIP i rozpakowywanie, linki udostępniania oraz
  zadania w tle na NAS-ie. Kopiuj, Wytnij i Wklej (Ctrl+C, Ctrl+X, Ctrl+V) działają przez schowek Windows w obie strony: między folderami
  na NAS-ie oraz między NAS-em a Eksploratorem plików.
- Download Station: dodawanie zadań pobierania z adresu, linku magnet albo pliku .torrent, wstrzymywanie, wznawianie i usuwanie.
- Administracja NAS-em: konta użytkowników, grupy i członkostwo, foldery udostępnione i ich uprawnienia, usługi plików z ustawieniami SMB,
  dzienniki systemowe, blokowanie adresów IP oraz aktualizacja DSM (online albo z pliku .pat).
- Centrum pakietów: instalowanie, aktualizowanie, naprawianie, uruchamianie, zatrzymywanie i odinstalowywanie pakietów, instalacja
  pliku SPK z komputera, źródła pakietów i ustawienia Centrum pakietów.
- USB Copy: tworzenie, edycja, uruchamianie i zatrzymywanie zadań kopiowania, z harmonogramem, filtrem plików i dziennikiem zadania.
- Hyper Backup: uruchamianie i anulowanie kopii zapasowych, przeglądanie wersji kopii, przywracanie elementu w oryginalne miejsce albo
  gdzie indziej oraz pobieranie pliku z kopii.
- Container Manager: kontenery (uruchamianie, zatrzymywanie, ponowne uruchamianie, wymuszone zatrzymanie, resetowanie, ustawienia,
  szczegóły i terminal), projekty Compose, obrazy (pobieranie, aktualizacja, wyszukiwanie, import i eksport), rejestry, sieci i dziennik
  Container Managera.
- Menedżer maszyn wirtualnych: włączanie, zamykanie systemu, ponowne uruchamianie i wymuszone wyłączanie maszyn oraz ich szczegóły.
- Surveillance Station: włączanie i wyłączanie kamer, uruchamianie i zatrzymywanie nagrywania ręcznego oraz podgląd i zapis zrzutu z
  kamery.

Logowanie obsługuje adres w sieci lokalnej, pełny adres https:// i identyfikatory QuickConnect, kody 2FA, zatwierdzanie logowania na
telefonie w Synology Secure SignIn oraz wymuszoną zmianę hasła, której może zażądać DSM.

## Wymagania

- Windows 10 w wersji 1607 lub nowszej (także LTSC 2021) albo Windows 11, 64-bitowy (x64). Program nie wymaga uprawnień administratora.
- Środowisko .NET Desktop Runtime 10.0 dla x64 ze [strony pobierania .NET 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)
  firmy Microsoft. Jego instalacja wymaga uprawnień administratora. Nie wystarczy samo środowisko .NET Runtime ani nowsza wersja, taka
  jak .NET 11. Gdy go brakuje, instalator proponuje jego pobranie i instalację.
- NAS Synology z DSM 7. Program był rozwijany i testowany z DSM 7.4.
- Konto na NAS-ie. Większość funkcji administracyjnych wymaga konta w grupie administratorów.

## Instalacja

Wydanie na [stronie Releases](https://github.com/Syntezatorpl/Win-DSMAccess/releases) może mieć dwa pliki z tym samym programem:
instalator, `Win-DSMAccess_<wersja>_x64_setup.exe`, i plik ZIP, `Win-DSMAccess_<wersja>_x64.zip`. Wersja 1.0.0 ma tylko plik ZIP.

### Za pomocą instalatora

1. Pobierz instalator i uruchom go. Instaluje on program tylko dla twojego użytkownika Windows, w folderze
   %LOCALAPPDATA%\Programs\DSM Access, i nie wymaga uprawnień administratora. Dodaje DSM Access do menu Start, a jeśli zechcesz, także
   na pulpit.
2. Jeśli brakuje środowiska .NET Desktop Runtime 10.0 dla x64, na stronie z dodatkowymi zadaniami instalator proponuje pobranie go od
   firmy Microsoft i instalację; ta opcja jest zaznaczona. Instalator uruchamia pobrany plik tylko wtedy, gdy ma on ważny podpis
   firmy Microsoft, a Windows prosi o uprawnienia administratora. Jeśli odznaczysz tę opcję albo instalacja środowiska się nie uda,
   DSM Access i tak zostanie zainstalowany, a ostatnia strona zaproponuje otwarcie strony pobierania .NET.
3. Na ostatniej stronie pole „Uruchom DSM Access” uruchamia program. Jest ono dostępne tylko wtedy, gdy środowisko jest zainstalowane.

Instalacja nowszej wersji na zainstalowanej zachowuje wybrany wcześniej folder. Aby usunąć program, wybierz DSM Access for Windows na
liście zainstalowanych aplikacji w Ustawieniach Windows. Deinstalator usuwa folder programu i skróty. Ustawienia, dane w Menedżerze
poświadczeń Windows (zobacz „Lokalizacja danych i ustawień aplikacji”) i środowisko .NET, z którego mogą korzystać inne programy,
zostają. Zapisane dane logowania usuń przed deinstalacją w oknie logowania: Plik, Zmień profil, a potem „Zapomnij dane logowania” albo
„Usuń profil”.

Instalator przyjmuje zwykłe opcje Inno Setup, na przykład `/VERYSILENT /SUPPRESSMSGBOXES` dla instalacji bez okien. Instalacja cicha
także pobiera i instaluje brakujące środowisko, co nadal wymaga uprawnień administratora; aby je pominąć, dodaj
`/MERGETASKS="!installruntime"`.

### Z pliku ZIP

1. Zainstaluj środowisko .NET Desktop Runtime 10.0 dla x64 (zobacz „Wymagania”), jeśli go jeszcze nie ma.
2. Rozpakuj plik ZIP do wybranego folderu, na przykład w folderze Dokumenty.
3. Uruchom dsm-access.exe.

Kopia z pliku ZIP poza własnym folderem zmienia tylko dane opisane w części „Lokalizacja danych i ustawień aplikacji”. Aby ją usunąć,
usuń jej folder. Zapisane dane logowania usuwa się wcześniej w oknie logowania: Plik, Zmień profil, a potem „Zapomnij dane logowania”
albo „Usuń profil”.

Ani program, ani instalator nie są podpisane cyfrowo. Przy pierwszym uruchomieniu filtr SmartScreen może ostrzec przed ich
uruchomieniem.

## Aktualizacje

Po uruchomieniu program pyta GitHub, czy na stronie Releases jest nowsze wydanie. Jeśli tak, nad oknem logowania, albo nad listą modułów,
gdy wznowiono zachowaną sesję, otwiera się okno, gdy tylko nic innego się w nim nie dzieje. Okno podaje nową wersję i sposób instalacji, a
w polu tekstowym, które można czytać wiersz po wierszu, zmiany wszystkich wersji nowszych od twojej, z pliku CHANGELOG.md (po angielsku).
Enter i Esc zamykają okno bez instalowania („Nie teraz”); aktualizację rozpoczyna przycisk „Pobierz i zainstaluj”. Polecenie Pomoc,
Sprawdź aktualizacje na liście modułów sprawdza w każdej chwili i mówi też, że masz najnowszą wersję.

„Pobierz i zainstaluj” pobiera plik wydania i porównuje jego rozmiar i sumę SHA-256 z wartościami, które podaje GitHub. Potem program
zamyka się jak po poleceniu Zakończ (najpierw pyta, jeśli trwają operacje), a małe okno „DSM Access – instalowanie aktualizacji” mówi, co
się dzieje. Kopię zainstalowaną instalatorem aktualizuje nowy instalator, bez okien i pytań; kopia z pliku ZIP dostaje w swoim folderze
pliki z nowego pliku ZIP, a inne pliki, na przykład folder `Languages`, zostają. Następnie program uruchamia się ponownie, a okno
logowania mówi, czy instalacja się udała. Jeśli się nie udała, zostaje poprzednia wersja, a komunikat mówi dlaczego.

W oknie ustawień programu (Ctrl+przecinek na liście modułów) można wyłączyć „Sprawdzaj aktualizacje po uruchomieniu programu” i wybrać
kanał aktualizacji: „Stabilny” proponuje tylko wydania; „Beta (wersje testowe)” proponuje także wersje oznaczone na GitHubie jako
przedpremierowe, które pojawiają się przed wydaniem i mogą zawierać błędy. Żaden kanał nie proponuje wersji starszej niż twoja.

## Pierwsze uruchomienie

1. Wpisz adres NAS-a. Przykłady: nas.local albo 192.168.1.10 (przyjmowany jest HTTPS na porcie 5001), https://nas.example.com (port 443),
   192.168.1.10:5001 albo identyfikator QuickConnect zapisany jako qc:moj-nas.
2. Wpisz nazwę użytkownika i hasło, a potem naciśnij Enter.
3. Jeśli NAS używa certyfikatu z podpisem własnym, program pokaże jego odcisk SHA-256 i zapyta, czy mu zaufać. Przed akceptacją porównaj
   odcisk z tym, który pokazuje DSM.
4. Jeśli konto ma włączone 2FA, wpisz kod 2FA albo zatwierdź logowanie w Secure SignIn na telefonie.
5. Otworzy się lista modułów. Wybierz moduł strzałkami i naciśnij Enter.

Domyślnie nic nie jest zapisywane: sesja istnieje tylko w pamięci, a program wylogowuje się przy zamknięciu. Okno logowania ma cztery
osobne opcje, wszystkie wyłączone dla nowego połączenia:

- Zapisz profil: zachowuje adres i nazwę użytkownika (bez hasła). Pozostałe trzy opcje go wymagają.
- Zapamiętaj hasło: wpisuje hasło po wybraniu profilu. Inne programy uruchomione na tym samym koncie Windows mogą je odczytać.
- Zachowaj sesję po zamknięciu programu: następne uruchomienie wznawia sesję bez hasła. Polecenie Wyloguj kończy sesję i usuwa jej
  zapis.
- Zaufaj temu urządzeniu: kolejne logowania mogą pominąć kod 2FA. Zaufanie jest zapisane także na NAS-ie i cofa się je w DSM.

## Obsługa z czytnikami ekranu

Program używa standardowych kontrolek Windows, więc czytniki ekranu odczytują go zwykłymi poleceniami. Listy są tabelami z nagłówkami
kolumn. Tekst tylko do odczytu, taki jak stany, odciski certyfikatów, dzienniki i terminal kontenera, jest w polach tekstowych, które
można czytać strzałkami i których zawartość można kopiować.

Klawisze działające w każdym oknie:

- Tab i Shift+Tab: następna i poprzednia kontrolka.
- Shift+F10 albo klawisz menu kontekstowego: polecenia dla zaznaczonych pozycji.
- Enter: polecenie domyślne. Esc: zamknięcie okna.

Klawisze listy modułów i okien modułów:

- Alt albo F10: pasek menu. Okna System i pamięć masowa, Administracja NAS, Centrum pakietów i Container Manager go nie mają. W oknach
  Download Station, USB Copy, Hyper Backup, Menedżer maszyn wirtualnych i Surveillance Station menu „Akcje” zawiera wszystkie polecenia
  modułu.
- F5: odświeżenie, w oknach modułów. Administracja NAS odświeża się przyciskiem Odśwież albo klawiszem Enter poza listą.
- Ctrl+Shift+T: lista operacji programu (pobieranie, wysyłanie i zadania NAS-a) oraz historia zdarzeń tej sesji.
- F1: skróty klawiszowe bieżącego okna.

Skróty wszystkich okien wymienia plik [docs/KEYBOARD.pl.md](docs/KEYBOARD.pl.md), a dokładniejszy opis każdego modułu jest w pliku
[docs/USER-GUIDE.pl.md](docs/USER-GUIDE.pl.md).

W potwierdzeniach zmian nieodwracalnych Enter i Esc wybierają Anuluj albo Nie.

Okna, które odświeżają się same, mają przycisk „Wstrzymaj odświeżanie”, żeby czytnik ekranu nie tracił fokusu, gdy aktualizują się dane.
Pauza niczego nie anuluje na NAS-ie, a F5 nadal odświeża na żądanie. Okna, w których zatrzymuje się tylko wyświetlany tekst, a praca
trwa dalej (na przykład transfer albo aktualizacja DSM), mają przycisk „Wstrzymaj odświeżanie widoku”; wynik końcowy i tak zostanie
ogłoszony i zapisany.

Listy zachowują zaznaczony wiersz i miejsce czytania przy odświeżaniu. Sortowanie jest w menu kontekstowym (Shift+F10, „Sortuj według”),
a nagłówek kolumny mówi, jak lista jest posortowana.

## Warto wiedzieć

- Nie ma konieczności trzymania na wierzchu okna trwającej operacji. Zamknięcie okna modułu nie zatrzymuje transferu ani zadania na NAS-ie;
  można je śledzić na liście operacji (Ctrl+Shift+T).
- Pobierany plik jest najpierw zapisywany pod nazwą tymczasową w folderze docelowym. Plik jest podmieniany w miejscu docelowym dopiero po
  odebraniu i sprawdzeniu całego transferu; gdy pobieranie się nie uda albo zostanie anulowane, istniejący plik zostaje bez zmian.
- Program nie powtarza polecenia, którego wyniku nie mógł potwierdzić. Gdy NAS przestał odpowiadać po wysłaniu żądania, program informuje
  użytkownika, że wynik jest nieznany, i proponuje ponowne sprawdzenie zamiast drugiego wysłania polecenia.
- Adres http:// wysyła hasło i sesję bez szyfrowania. Program za każdym razem pyta o zgodę.
- Jeśli NAS wymaga wersji TLS, której nie oferuje Windows, program używa własnego klienta TLS. Ten klient nie korzysta z serwera proxy
  systemu; gdy połączenie się nie udaje, dodaj wyjątek proxy dla adresu NAS-a albo włącz TLS 1.2 w DSM.
- Aktualizacji DSM nie można cofnąć ani przerwać, a w czasie instalacji (zwykle 10 do 20 minut) NAS jest niedostępny. Program wysyła
  polecenie instalacji jeden raz i potwierdza powodzenie dopiero po odczytaniu nowej wersji DSM.

## Lokalizacja danych i ustawień aplikacji

- Zapisane profile, hasła, sesje, tokeny urządzenia i zaakceptowane certyfikaty są w Menedżerze poświadczeń Windows, tylko dla bieżącego
  użytkownika Windows.
- Zaakceptowany certyfikat jest przypisany do adresu i portu NAS-a. Usuwa się go razem z ostatnim zapisanym profilem, który używa tego
  adresu; odnowiony certyfikat ma nowy odcisk i jest sprawdzany od nowa. Certyfikat zaakceptowany bez zapisania profilu zostaje
  w Menedżerze poświadczeń; można go tam usunąć.
- Ustawienia programu (język interfejsu, sprawdzanie aktualizacji po uruchomieniu i kanał aktualizacji) są w pliku
  %APPDATA%\DSMAccess\settings.json.
- Aktualizacja jest pobierana do folderu `DSMAccess-update-<numer>` w %TEMP%, który po instalacji jest usuwany. Jeśli instalator zawiedzie,
  jego dziennik zostaje w %TEMP% jako `DSMAccess-setup-<wersja>-<data>.log`, a komunikat go wskazuje.
- Program nie zbiera żadnych danych telemetrycznych i nie wyświetla reklam. Łączy się tylko z twoim NAS-em, przy identyfikatorach
  QuickConnect także z serwerami QuickConnect firmy Synology, a w sprawie aktualizacji z GitHubem (zobacz „Aktualizacje”). Sprawdzanie
  aktualizacji wysyła tylko nazwę i wersję programu.

## Język

Interfejs dopasowuje się do języka wyświetlania Windows: polski w polskim systemie, angielski w pozostałych. Aby wybrać język samodzielnie,
użyj pola „Język interfejsu” w oknie logowania albo w oknie ustawień programu (Ctrl+przecinek na liście modułów). Zmiana działa po
ponownym uruchomieniu programu.

Teksty programu są w plikach językowych, po jednym na język. Tłumaczenie na inny język można wypróbować bez budowania programu: wystarczy
umieścić jego plik w folderze `Languages` obok dsm-access.exe. Jak przygotować tłumaczenie, opisuje plik [TRANSLATING.md](TRANSLATING.md)
(po angielsku).

## Znane ograniczenia

- Tylko Windows x64. Nie ma wersji ARM64.
- Program i instalator nie są podpisane cyfrowo, więc SmartScreen ostrzega przy pierwszym uruchomieniu.
- Wersja 1.0.0 nie sprawdza aktualizacji; z niej następną wersję trzeba raz zainstalować ręcznie. Pobrana aktualizacja jest porównywana
  z sumą SHA-256, którą GitHub podaje dla pliku: to dowodzi, że dotarła cała z wydania, ale nie tego, kto ją zbudował, bo pliki nie są
  podpisane.
- Program był testowany z DSM 7.4. Inne wersje DSM 7 powinny działać, ale nie były testowane. Aktualizacji DSM online nie sprawdzono na
  prawdziwym NAS-ie z oczekującą aktualizacją.
- Procesy i usługi w module System i pamięć masowa są tylko do podglądu, bo API DSM nie pozwala ich kończyć.
- Hyper Backup przywraca jeden zaznaczony element naraz.
- Zadań USB Copy z ustawieniem, którego program nie rozpoznaje, nie da się edytować w programie; edytuje się je w DSM.
- Część ustawień DSM nie jest tu dostępna. Gdy program nie potrafi w pełni odczytać odpowiedzi DSM, nie zmienia danego elementu i odsyła
  do DSM, zamiast zgadywać.
- Menedżer poświadczeń Windows bywa niedostępny w niektórych sesjach sieciowych lub usługowych; zapisane dane logowania nie działają
  w takich przypadkach.

Błędy i propozycje można zgłaszać na GitHubie (Issues); formularze zgłoszeń są po angielsku. Prosimy o podanie wersji programu,
czytnika ekranu i jego wersji oraz wersji DSM. Problemy z bezpieczeństwem prosimy zgłaszać prywatnie, jak opisuje plik
[SECURITY.md](SECURITY.md) (po angielsku), który wyjaśnia też, jak program przechowuje dane logowania i sprawdza certyfikaty.

## Budowanie ze źródeł

Potrzebny jest .NET 10 SDK (wersja 10.0.404 albo nowsza z gałęzi 10.0, zobacz global.json).

```powershell
git clone https://github.com/Syntezatorpl/Win-DSMAccess.git
cd Win-DSMAccess
dotnet build -c Release
dotnet run --project DsmAccess.WinForms -c Release
```

Testy, publikację i listę kontrolną wydania opisuje [BUILD.md](BUILD.md) (po angielsku). Zasady współpracy przy rozwoju programu opisuje
[CONTRIBUTING.md](CONTRIBUTING.md) (po angielsku). Budowę kodu programu opisuje
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) (po angielsku).

## Podziękowania

Dziękuję Panu Mathieu Martinowi za pracę i wysiłek włożony w oryginalny DSM Access dla macOS, na którym opiera się ten program (wersja 1.4).
Jego projekt, nastawienie na użytkowników czytników ekranu i znajomość API DSM umożliwiły powstanie tego portu dla Windows. Oryginał jest
pod adresem [github.com/math65/dsmaccess](https://github.com/math65/dsmaccess).

## Licencja

Licencja MIT. Zobacz [LICENSE](LICENSE). Licencja zachowuje notę o prawach autorskich Mathieu Martina do oryginalnego programu i dodaje
notę autora portu. Składniki używane przez program i ich licencje wymienia plik [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
(po angielsku).
