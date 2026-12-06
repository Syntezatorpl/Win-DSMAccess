# Skróty klawiszowe

[English version of this file](KEYBOARD.md)

To jest lista skrótów klawiszowych programu DSM Access for Windows, okno po oknie. Nazwy poleceń są podane tak, jak w polskim
interfejsie. Działanie modułów opisuje [USER-GUIDE.pl.md](USER-GUIDE.pl.md), a podstawy obsługi z czytnikiem ekranu są
w [README.pl.md](../README.pl.md).

Na liście modułów i w każdym oknie modułu F1 pokazuje skróty bieżącego okna.

## W każdym oknie

- Tab i Shift+Tab: następna i poprzednia kontrolka.
- Alt i podkreślona litera: pole albo przycisk z tą literą. Czytniki ekranu podają literę razem z nazwą kontrolki.
- Enter: przycisk domyślny okna. Na liście Enter wykonuje polecenie dla zaznaczonego wiersza, jeśli okno je ma; opisy okien poniżej
  mówią, jakie.
- Esc: Zamknij albo Anuluj.
- W potwierdzeniach zmian nieodwracalnych Enter i Esc wybierają Anuluj albo Nie.
- Shift+F10 albo klawisz menu kontekstowego: menu podręczne listy z poleceniami dla zaznaczonych wierszy.

## Listy

- Strzałki, Home, End, Page Up i Page Down: ruch po liście.
- Na listach, na których można zaznaczyć kilka wierszy, Shift ze strzałkami rozszerza zaznaczenie.
- Shift+F10, potem „Sortuj według”: kolumna sortowania, „Rosnąco” albo „Malejąco”, „Kolejność wczytania” (bez sortowania),
  „Sortuj ponownie” i „Sortuj na bieżąco”. Nagłówek posortowanej kolumny podaje kierunek. W oknach z menu „Akcje” polecenie
  „Sortuj według” jest także tam.
- Bez „Sortuj na bieżąco” automatyczne odświeżanie nie przestawia wierszy.

## Okno logowania

- Enter: Zaloguj.
- Esc: Zamknij. W trakcie logowania pierwsze Esc je przerywa, także oczekiwanie na zatwierdzenie w Secure SignIn; kolejne Esc zamyka
  okno.

## Lista modułów

- Strzałki, Home i End: wybór modułu.
- Enter: Otwórz.
- Alt albo F10: pasek menu z menu Plik, Operacje i Pomoc.
- Ctrl+przecinek: Ustawienia programu (menu Plik).
- Ctrl+Shift+T: Lista operacji (menu Operacje).
- F1: Skróty klawiszowe (menu Pomoc).
- Esc albo Alt+F4: Zakończ. Zamyka program i wylogowuje, chyba że wybrano „Zachowaj sesję po zamknięciu programu”. Jeśli trwają
  operacje, program najpierw pyta.

## Klawisze każdego okna modułu

- F1: Skróty klawiszowe.
- Ctrl+Shift+T: Lista operacji programu, z operacjami i historią zdarzeń tej sesji. Działa w każdym miejscu okna modułu.
- F5: Odśwież, w oknach Pliki, System i pamięć masowa, Centrum pakietów, Container Manager, Download Station, USB Copy, Hyper Backup,
  Menedżer maszyn wirtualnych i Surveillance Station. W Administracji NAS służy do tego przycisk Odśwież albo Enter poza listą.
- Esc: Zamknij.

## Download Station, USB Copy, Hyper Backup, Menedżer maszyn wirtualnych i Surveillance Station

Te pięć okien ma jeden układ: pole wyszukiwania, listę, pole „Zaznaczenie”, pole stanu i rząd przycisków.

- Alt albo F10: menu „Akcje”. Zawiera wszystkie polecenia okna, a po nich „Sortuj według”, Odśwież, „Wstrzymaj odświeżanie”, „Lista
  operacji programu”, „Skróty klawiszowe” i Zamknij.
- Shift+F10: polecenia okna dla zaznaczonych wierszy.
- Enter poza listą: Odśwież.

### Download Station

- Ctrl+Shift+N: Dodaj pobranie.
- Delete: Usuń. Program najpierw pyta.
- „Dodaj plik torrent” jest w menu „Akcje” i w menu podręcznym.

### USB Copy

- Ctrl+Shift+N: Utwórz zadanie.
- Enter na zadaniu: Ustawienia zadania.
- W oknie filtru plików: Enter w polu „Nowa reguła” dodaje regułę (tak jak „Dodaj regułę”), a Delete na liście „Dodane reguły” usuwa
  zaznaczoną regułę.
- W oknie „Dziennik USB Copy”: Enter w polu „Szukaj w dzienniku” działa jak „Zastosuj filtr”.

### Hyper Backup

- Enter na zadaniu: Wersje.
- W oknie wersji: Ctrl+Tab przełącza karty Wersje i Miejsce docelowe, a Enter na wersji to „Przeglądaj i przywróć”.
- W oknie wersji kopii zapasowej:
  - Enter otwiera folder albo pobiera plik.
  - Backspace: Folder nadrzędny.
  - Ctrl+Shift+D: Pobierz plik.

### Menedżer maszyn wirtualnych

- Enter na maszynie wirtualnej: Informacje.

### Surveillance Station

- Enter na kamerze: Zrzut z kamery.

## Pliki (File Station)

Pasek menu ma menu Akcje, Nawigacja i Narzędzia. Menu podręczne listy (Shift+F10) oferuje Otwórz i polecenia dla zaznaczonych
elementów, w tym Pobierz.

Poruszanie się:

- Enter: Otwórz. Otwiera folder albo otwiera plik w programie, którego Windows używa dla jego typu. Zmiany zapisane w tym programie są
  wysyłane na NAS.
- Backspace: Folder nadrzędny.
- F5: Odśwież.
- Alt+Page Up i Alt+Page Down: Poprzednia strona i Następna strona długiego folderu.

Zaznaczanie:

- Ctrl+A: zaznacza wszystko na tej stronie listy.
- Ctrl+Spacja: zaznacza albo odznacza bieżący element.
- Shift ze strzałkami: rozszerza zaznaczenie.

Zmiany:

- Ctrl+S: Pobierz. Zapisuje zaznaczone elementy na tym komputerze; kilka elementów albo folder jest pobieranych jako jeden plik ZIP.
- F2: Zmień nazwę.
- Delete: Usuń. Program najpierw pyta.
- F2, Delete, Ctrl+C i Ctrl+X działają tylko wtedy, gdy fokus jest na liście.
- Ctrl+N: Nowy folder.
- Ctrl+O: Wyślij pliki. Ctrl+Shift+O: Wyślij folder.
- Ctrl+C: Kopiuj. Ctrl+X: Wytnij. Zaznaczone elementy trafiają do schowka Windows. Wkleisz je w innym folderze na NAS-ie albo w
  Eksploratorze plików.
- Ctrl+V: Wklej, do bieżącego folderu. Elementy skopiowane albo wycięte na NAS-ie są kopiowane albo przenoszone na NAS-ie. Pliki
  skopiowane albo wycięte w Eksploratorze plików są wysyłane; po wycięciu są przenoszone.
- Ctrl+Shift+C: Kopiuj do. Ctrl+Shift+X: Przenieś do. Oba otwierają okno „Wybierz folder na NAS-ie”, w którym wybierasz folder albo
  wpisujesz jego ścieżkę.
- Ctrl+Shift+Z: Utwórz archiwum ZIP. Ctrl+Shift+E: Rozpakuj archiwum.

Narzędzia:

- Alt+Enter: Właściwości.
- Ctrl+F: Szukaj, w bieżącym folderze.
- Ctrl+D: Dodaj bieżący folder do ulubionych. Ctrl+Shift+D: Usuń bieżący folder z ulubionych.
- Ctrl+B: Ulubione.
- Ctrl+E: Pliki otwarte z NAS-a.
- Ctrl+L: Utwórz link udostępniania. Ctrl+Shift+L: Linki udostępniania.
- Ctrl+T: Zadania w tle, czyli zadania File Station trwające na NAS-ie.
- Ctrl+Shift+T: Operacje programu.

W oknach otwieranych z modułu Pliki:

- Wyniki wyszukiwania: Enter na wyniku to „Przejdź do lokalizacji”.
- Ulubione: Enter to „Przejdź”, a Delete to „Usuń z ulubionych”.
- Linki udostępniania: Delete usuwa zaznaczone linki.
- Wybierz folder na NAS-ie: Enter na liście otwiera zaznaczony folder. W polu „Ścieżka folderu” możesz wpisać ścieżkę, na przykład
  /dane/zdjęcia: Enter wybiera ten folder, a „Przejdź” tylko go otwiera.
- Pliki otwarte z NAS-a: Enter to „Otwórz ponownie”, a Delete to „Usuń z listy”.

## System i pamięć masowa

- Pole „Sekcja”: strzałki w górę i w dół zmieniają sekcję, a Tab przechodzi do jej zawartości.
- F5: Odśwież.
- Enter poza listą: Odśwież.
- Delete w sekcji Aktywne połączenia: Rozłącz sesję.
- Delete w sekcji Urządzenia zewnętrzne: Wysuń urządzenie.

## Administracja NAS

- Pole „Sekcja”: strzałki w górę i w dół zmieniają sekcję, a Tab przechodzi do jej zawartości.
- Enter poza listą: Odśwież, dla bieżącej sekcji.
- Konta użytkowników: Delete na koncie to Usuń.
- Grupy i członkostwo: Delete na grupie to Usuń.
- Foldery udostępnione i uprawnienia: Enter na folderze to Edytuj, a Delete to Usuń.
- Usługi plików: Enter na SMB to „Ustawienia SMB”.
- Dzienniki systemowe: Enter w polu „Szukaj w dzienniku” uruchamia wyszukiwanie.
- Blokowanie adresów IP: Delete na adresie to Odblokuj.

## Centrum pakietów

- Ctrl+Tab: przełącza karty Zainstalowane i Katalog pakietów.
- F5: Odśwież.
- Enter na pakiecie: Szczegóły.
- W oknie źródeł pakietów: Enter na źródle to Edytuj.

## Container Manager

- Ctrl+Tab i Ctrl+Shift+Tab: następna i poprzednia karta (Kontenery, Projekty Compose, Obrazy, Rejestry, Sieci i Dziennik).
- F5: odświeża bieżącą kartę.
- Kontenery: Enter na kontenerze to Szczegóły.
- Projekty Compose: Enter na projekcie to Szczegóły.
- Rejestry: Enter na rejestrze to Edytuj.
- Dziennik: Enter w polu „Szukaj” od razu uruchamia wyszukiwanie na NAS-ie.
- Szczegóły kontenera: Ctrl+Tab przełącza karty.

Terminal kontenera:

- Enter w polu „Polecenie”: Wykonaj.
- Ctrl+Break w polu „Polecenie”: to samo co przycisk „Zatrzymaj polecenie (Ctrl+C)”, który wysyła Ctrl+C do polecenia działającego
  w kontenerze.
- Ctrl+C kopiuje zaznaczony tekst, jak w każdym polu tekstowym.

## Operacje programu

Okno otwiera się skrótem Ctrl+Shift+T z listy modułów albo z dowolnego okna modułu.

- Enter: Pokaż podgląd zaznaczonej operacji.
- Esc: Zamknij.
