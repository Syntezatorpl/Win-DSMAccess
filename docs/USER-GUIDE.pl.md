# Opis obsługi modułów

[English version of this file](USER-GUIDE.md)

Ten opis wyjaśnia, jak działają okna programu DSM Access for Windows, moduł po module. Uzupełnia [README.pl.md](../README.pl.md),
które opisuje instalację, pierwsze uruchomienie, opcje logowania i podstawy obsługi z czytnikiem ekranu. Klawisze każdego okna
wymienia [KEYBOARD.pl.md](KEYBOARD.pl.md). Sposób przechowywania danych logowania i sprawdzania certyfikatów opisuje
[SECURITY.md](../SECURITY.md) (po angielsku).

Nazwy okien, pól i przycisków są podane tak, jak w polskim interfejsie.

## Logowanie

- Wybranie zapisanego profilu wpisuje adres i nazwę użytkownika, a przy „Zapamiętaj hasło” także hasło. Samo logowanie zaczyna się
  dopiero po naciśnięciu „Zaloguj”. Przy uruchomieniu programu sesja zachowana opcją „Zachowaj sesję po zamknięciu programu” jest
  wznawiana automatycznie.
- Jeśli adres HTTPS trafi na port, który odpowiada nieszyfrowanym HTTP, program to mówi. Użyj portu HTTPS (domyślnie 5001) albo wpisz
  adres jako http://adres:5000, jeśli godzisz się na połączenie bez szyfrowania.
- Logowanie albo wymuszona zmiana hasła, która przekroczy czas, nie jest wysyłana ponownie, bo program nie wie, czy NAS ją otrzymał.
  Spróbuj ponownie samodzielnie.
- Gdy DSM wymaga nowego hasła, wpisz je dwa razy, w polach „Nowe hasło” i „Powtórz nowe hasło”.
- „Zaufaj temu urządzeniu” zapisuje tylko token urządzenia; nie zapisuje hasła ani sesji. „Zapomnij dane logowania” usuwa token na tym
  komputerze, ale NAS nadal ma urządzenie na liście zaufanych, dopóki nie usuniesz go w DSM.
- „Wyloguj” kończy sesję na NAS-ie i usuwa jej zapis; profil, hasło i token urządzenia zostają. „Zakończ” i „Zmień profil” zostawiają
  sesję, którą wybrano do zachowania, a w pozostałych przypadkach wylogowują.
- Gdy DSM zakończy sesję, wszystkie okna tej sesji się zamykają, a okno logowania otwiera się z wyjaśnieniem. Przerwana operacja nie
  jest powtarzana; po ponownym zalogowaniu sprawdź jej wynik.

## Lista modułów i sesja

- Lista modułów ma trzy kolumny: Moduł, Grupa i Sekcje okna. Jedna pozycja otwiera jedno okno.
- Okna System i pamięć masowa oraz Administracja NAS mają kilka sekcji. Wybiera się je w polu „Sekcja” na górze okna: strzałki od razu
  zmieniają sekcję, a Tab przechodzi do jej zawartości. Okno otwarte ponownie w tej samej sesji zaczyna od sekcji używanej ostatnio.
- Pole „Stan sesji” pod listą podaje NAS, konto, adres, to, czy połączenie jest szyfrowane, liczbę trwających operacji, nowe wpisy
  w historii zdarzeń, a w czasie śledzenia aktualizacji DSM także jej stan.
- Zamknięcie okna modułu nie zatrzymuje jego operacji. Jeśli jakieś trwają, program podaje ich liczbę i przypomina o Ctrl+Shift+T.
- „Ustawienia programu” (Ctrl+przecinek) to ustawienia samego programu: język interfejsu, „Sprawdzaj aktualizacje po uruchomieniu
  programu” i kanał aktualizacji (Stabilny albo Beta). Ustawienia NAS-a, takie jak konta, foldery udostępnione, usługi i aktualizacja DSM,
  są w Administracji NAS.
- Pomoc, Sprawdź aktualizacje szuka nowej wersji tego programu na GitHubie. Okno mówi, że masz najnowszą wersję, albo pokazuje nową
  wersję i zmiany od twojej; „Pobierz i zainstaluj” pobiera ją, zamyka program jak polecenie Zakończ, instaluje ją i uruchamia program
  ponownie. Enter i Esc zamykają okno bez instalowania („Nie teraz” albo „Zamknij”); w czasie pobierania Esc je anuluje. To samo okno
  otwiera się samo po uruchomieniu programu, gdy jest nowa wersja, chyba że sprawdzanie po uruchomieniu jest wyłączone.
- Jeśli przy zakończeniu, wylogowaniu albo zmianie profilu trwają operacje, program najpierw pyta, a odpowiedź Nie zachowuje sesję.
  Zakończenie sesji zatrzymuje pobieranie i wysyłanie: pliki lokalne zostają bez zmian, a wysyłany plik może nie dotrzeć. Kopiowanie,
  przenoszenie, usuwanie i archiwa trwają na NAS-ie, ale program przestaje je śledzić. Zatrzymuje się też śledzenie aktualizacji DSM;
  sama instalacja trwa dalej.

## Praca w oknach

### Okna aplikacji

- Download Station, USB Copy, Hyper Backup, Menedżer maszyn wirtualnych i Surveillance Station mają jeden układ: pole wyszukiwania,
  listę, pole „Zaznaczenie”, pole stanu i najwyżej cztery główne przyciski, a po nich Odśwież, „Wstrzymaj odświeżanie” i Zamknij.
- Każde polecenie tych okien jest też w menu „Akcje” i w menu podręcznym listy. Polecenie, którego w danej chwili nie można użyć,
  zostaje w menu, a jego opis mówi dlaczego.
- Pole wyszukiwania filtruje tylko listę już wczytaną z NAS-a. Jego etykieta podaje przeszukiwane kolumny, na przykład „nazwa, stan,
  folder”.
- Pole „Zaznaczenie” mówi, ilu wierszy dotyczy polecenie. W Download Station i Surveillance Station można zaznaczyć kilka wierszy;
  pozostałe trzy okna działają na jednym wierszu naraz.
- Download Station i Surveillance Station mówią, kiedy lista jest niepełna: gdy NAS zgłasza więcej pozycji, niż program pokazuje
  (najwyżej 10 000 pobrań albo 2000 kamer). Gdy NAS nie podaje łącznej liczby, program mówi, że nie potwierdzono, że lista jest pełna.

### Automatyczne odświeżanie

- Download Station i Menedżer maszyn wirtualnych odświeżają się co 5 sekund, Surveillance Station co 10 sekund, a Hyper Backup i USB
  Copy co 3 sekundy, gdy trwa jakieś zadanie.
- Container Manager odświeża karty Kontenery i Dziennik oraz szczegóły kontenera co 5 sekund, gdy są widoczne.
- W oknie System i pamięć masowa sekcje Monitor zasobów, Usługi, Procesy i Urządzenia zewnętrzne odświeżają się co 5 sekund po
  naciśnięciu „Wznów odświeżanie”. Przy każdym otwarciu sekcji automatyczne odświeżanie jest wyłączone.
- Zadania File Station w tle odświeżają się co 3 sekundy, gdy jakieś zadanie trwa, a lista operacji co sekundę.
- Gdy włączone jest „Wstrzymaj odświeżanie”, program nie odczytuje z NAS-a danych tego okna. Na NAS-ie nic się nie zatrzymuje: zadania
  File Station, kontenery, pobierania i kopie zapasowe działają dalej. Odśwież (albo F5, jeśli okno go obsługuje) nadal wczytuje dane
  na żądanie.
- Gdy włączone jest „Wstrzymaj odświeżanie widoku”, wynik końcowy i tak trafia jako ostatni wiersz do pola stanu, bez przesuwania
  kursora.
- „Sortuj na bieżąco” w menu „Sortuj według” sortuje listę na nowo przy każdym odświeżeniu. Domyślnie jest wyłączone, bo przestawianie
  wierszy może sprawić, że czytnik ekranu straci miejsce.

### Lista operacji i historia zdarzeń

Ctrl+Shift+T otwiera okno „Operacje programu” z listy modułów albo z dowolnego okna modułu.

- Lista „Operacje tej sesji” pokazuje pobieranie, wysyłanie i zadania File Station uruchomione przez program (kopiowanie,
  przenoszenie, usuwanie, kompresję i rozpakowywanie), także te z okien już zamkniętych.
- Kolumny to Operacja (rodzaj, nazwa i stan), Cel (co i dokąd), Stan i Postęp.
- „Szczegóły operacji” opisują zaznaczoną operację. Przy pobieraniu wiersze „Cel” i „Elementy” podają pełną ścieżkę lokalną; komunikat
  na koniec pobierania podaje tylko nazwę pliku i jego rozmiar.
- „Pokaż podgląd” ponownie otwiera okno postępu. „Anuluj operację” prosi o przerwanie pracy i jest dostępne tylko wtedy, gdy operację
  można jeszcze anulować.
- „Sprawdź ponownie” dotyczy zadania na NAS-ie o nieznanym wyniku. Odczytuje stan zadania i nigdy nie wysyła polecenia ponownie.
- „Historia zdarzeń sesji” zawiera wyniki, zakończenia w tle, ostrzeżenia i błędy sesji, najnowsze na końcu. Mieści 500 ostatnich
  wpisów; starsze są usuwane z adnotacją. Komunikaty o postępie nie są zapisywane. Nowe wpisy nie przesuwają kursora ani zaznaczenia.
- Zakończenie w tle nigdy nie przenosi fokusu. Jest ogłaszane i zapisywane w historii zdarzeń.

W oknach postępu:

- „Anuluj transfer” prosi o przerwanie transferu, a „Zamknij podgląd” zamyka tylko okno.
- W oknie postępu instalacji pakietu albo pobierania obrazu „Zatrzymaj w programie” kończy tylko wysyłanie albo śledzenie. Operacja
  przyjęta już przez NAS może trwać dalej i nic nie jest wycofywane.

### Zapisywanie zmian

- W trakcie zapisu Esc albo Anuluj przerywa tylko oczekiwanie. Żądanie mogło już dotrzeć do NAS-a i nie jest wysyłane ponownie. Okno
  zostaje otwarte z wpisanymi wartościami; zamyka się dopiero po udanym zapisie.
- Gdy odpowiedź NAS-a jest niepełna albo nieczytelna, program nie wstawia wartości domyślnych. Wartość, która jest tylko pokazywana,
  jest opisana jako nieznana albo kreską, a zmiana wymagająca brakującej wartości jest odrzucana.
- Ustawienia SMB, folder udostępniony i automatyczne aktualizacje pakietów są odczytywane ponownie przed wysłaniem zmiany. Jeśli ktoś
  inny zmienił je po wczytaniu okna, nic nie jest wysyłane; otwórz okno ponownie, żeby zobaczyć bieżące wartości.
- Zmiana w kilku krokach, na przykład ustawień SMB albo członków grupy, podaje wynik każdego kroku. Zastosowane kroki nie są cofane,
  a krok o nieznanym wyniku nie jest wysyłany ponownie. Tam, gdzie jest ponowienie („Ponów pozostałe zmiany” przy członkach grupy,
  „Popraw i ponów pozostałe zmiany” przy SMB, „Dodaj do brakujących grup” przy nowym koncie), wysyła ono tylko to, czego NAS nie
  potwierdził.
- Potwierdzenie zmiany nieodwracalnej podaje NAS, konto i adres. Przy połączeniu http:// mówi też, że połączenie jest bez szyfrowania.

### Pliki zapisywane na tym komputerze

- Nazwa pliku zakończona kropką albo spacją jest odrzucana, bo Windows zapisałby plik pod inną nazwą. Tak samo zastrzeżone nazwy
  urządzeń, takie jak CON, PRN, AUX, NUL, COM1 czy LPT1, z dowolnym rozszerzeniem.
- „Windows odmówił dostępu do pliku lub folderu” oznacza zwykle brak uprawnień, plik tylko do odczytu albo program antywirusowy. Plik
  używany przez inny program jest zgłaszany osobno: zamknij ten program i spróbuj ponownie.
- Jeśli pobieranie przyniesie stronę internetową zamiast pliku, jest to zwykle strona logowania NAS-a albo urządzenia po drodze, na
  przykład strona logowania sieci publicznej albo serwera proxy.

## Pliki (File Station)

- Zmiana nazwy (F2) dotyczy dokładnie jednego elementu. Usuń pyta przed trwałym usunięciem elementów.
- Jeden schowek obsługuje NAS i Windows. Kopiuj (Ctrl+C) i Wytnij (Ctrl+X) umieszczają zaznaczone elementy w schowku Windows; nic nie
  jest jeszcze wysyłane ani usuwane. Wklej (Ctrl+V) w innym folderze na NAS-ie kopiuje je albo przenosi na NAS-ie. Wklej w Eksploratorze
  plików albo na pulpicie przenosi je na ten komputer. Zaraz po skopiowaniu lub wycięciu program podaje elementy, których Windows nie
  przyjmie: nazwę niedozwoloną w Windows albo ścieżkę dłuższą niż 259 znaków liczonych od wklejanego folderu.
- Wklej (Ctrl+V) w module Pliki przyjmuje też pliki i foldery skopiowane albo wycięte w Eksploratorze plików i wysyła je do bieżącego
  folderu. Po wycięciu plik jest usuwany z tego komputera dopiero wtedy, gdy NAS pokazuje go w wysłanym rozmiarze, a plik nie zmienił
  się tutaj w międzyczasie. Zaznaczony folder jest usuwany tylko wtedy, gdy został pusty.
- Po wycięciu w module Pliki i wklejeniu w Eksploratorze plików oryginały na NAS-ie są usuwane dopiero wtedy, gdy Windows zgłosi
  wklejenie jako zakończone przeniesienie, tylko elementy, które dotarły w całości, i tylko gdy NAS pokazuje je bez zmian. Wycięte
  elementy można wkleić jeden raz.
- Każde wklejenie jest operacją programu (Ctrl+Shift+T) z postępem i wynikiem, także wklejenie w Eksploratorze plików. Nie zamykaj
  programu, zanim to wklejenie się skończy, bo pliki płyną z NAS-a przez program. Wylogowanie opróżnia schowek, jeśli nadal są w nim
  elementy z NAS-a.
- Kopiuj do (Ctrl+Shift+C) i Przenieś do (Ctrl+Shift+X) otwierają okno „Wybierz folder na NAS-ie”. Wybierz folder na liście albo wpisz
  jego ścieżkę, na przykład /dane/zdjęcia, i naciśnij Enter. Wklejenie elementów do ich własnego folderu albo folderu do niego samego
  jest odrzucane, zanim cokolwiek zostanie wysłane.
- Gdy w folderze docelowym są już elementy o tych samych nazwach, wybierz „Zachowaj istniejący element” albo „Zastąp istniejący
  element”. Jeśli program mógł sprawdzić tylko część dużego folderu, mówi o tym uwaga, a wybór dotyczy wtedy także nazw, których nie
  wykrył.
- Kopiowanie, przenoszenie, usuwanie, kompresja i rozpakowywanie są zadaniami na NAS-ie i trwają po zamknięciu okna. NAS często nie
  podaje wyniku każdego elementu, a elementy przetworzone przed zatrzymaniem zadania pozostają zmienione.
- Wysyłanie nie jest powtarzane po utraconej odpowiedzi. Elementy potwierdzone przez NAS przed anulowaniem zostają na NAS-ie.
- Wysyłanie pomija dowiązania, punkty połączenia i inne punkty ponownej analizy (także pliki zastępcze z chmury), pliki otwarte w innym
  programie, a przy „Zachowaj istniejący element” pliki o nazwach, które już istnieją. Zamknij inny program i wyślij te pliki ponownie.
- „Zadania w tle” (Ctrl+T) pokazują zadania File Station na NAS-ie: kopiowanie lub przenoszenie, usuwanie, kompresję, rozpakowywanie,
  obliczanie rozmiaru i obliczanie MD5. Okno ma przyciski „Zatrzymaj zadanie”, „Wyczyść zakończone” i Odśwież; F5 w nim nie działa.
- W wynikach wyszukiwania „Przejdź do lokalizacji” otwiera folder zaznaczonego wyniku z tym elementem zaznaczonym. Wymaga dokładnie
  jednego zaznaczonego wyniku.
- „Linki udostępniania” pokazują listę linków. Pole „Adresy zaznaczonych linków” zawiera adres każdego zaznaczonego linku, po jednym
  w wierszu, a „Kopiuj adres” je kopiuje. Kolumna „Wygasa” podaje datę od NAS-a, bez strefy czasowej.
- Przy tworzeniu linku z opcją „Ustaw datę wygaśnięcia” do NAS-a trafia tylko data, która musi być późniejsza niż dzisiejsza. Godzinę
  ustala NAS.

### Otwieranie plików i zapisywanie zmian

- Otwórz (Enter) działa na jednym elemencie. Plik jest pobierany do osobnego folderu w %TEMP%\DSMAccess\Opened i otwierany w programie,
  którego Windows używa dla jego typu; dla typu bez programu Windows pokazuje okno „Otwórz za pomocą”. Pobierz (Ctrl+S) zapisuje
  zaznaczone elementy na tym komputerze, kilka elementów albo folder jako jeden plik ZIP.
- Zmiany zapisane w tym programie są wysyłane na NAS w miejsce pliku kilka sekund po tym, jak program przestanie zapisywać. Wysyłanie
  widać w operacjach programu (Ctrl+Shift+T), jak każde inne. Plik zapisany ponownie bez zmian nie jest wysyłany.
- Przed każdym wysłaniem program sprawdza, czy plik na NAS-ie jest nadal tą wersją, którą otworzył. Jeśli ktoś w międzyczasie go
  zmienił, usunął albo przeniósł, nic nie jest wysyłane, a okno „Pliki otwarte z NAS-a” (Ctrl+E) pokazuje konflikt. „Zapisz na NAS-ie”
  w tym oknie zastępuje plik na NAS-ie Twoją kopią, po potwierdzeniu.
- Zapis, którego NAS odmówił, jest ponawiany po następnej zmianie pliku; „Zapisz na NAS-ie” próbuje od razu. Zapis o nieznanym wyniku
  nigdy nie jest wysyłany ponownie sam z siebie.
- Plik, którego NAS nie pozwala Twojemu kontu zmieniać, otwiera się tylko do odczytu. Plik, który może uruchomić program lub skrypt,
  na przykład .exe, .bat albo .js, przed otwarciem wymaga potwierdzenia.
- Ponowne otwarcie tego samego pliku otwiera tę samą kopię, dopóki ma ona zmiany albo dopóki NAS ma wersję, z której powstała.
  W przeciwnym razie pobierana jest nowa kopia bieżącej wersji, a wcześniejsza zostaje na liście.
- „Pliki otwarte z NAS-a” (Ctrl+E) to lista kopii z tej sesji wraz z ich stanem. Enter otwiera kopię ponownie. Delete usuwa ją z listy
  i kasuje kopię; przy kopii ze zmianami, których może nie być na NAS-ie, program najpierw pyta.
- Po zakończeniu sesji kopie bez niezapisanych zmian są kasowane. Jeśli kopia może mieć zmiany, których nie ma na NAS-ie, program pyta
  przed zakończeniem sesji, a takie kopie zostają w %TEMP%\DSMAccess\Opened.

## System i pamięć masowa

- Sekcje to Informacje o NAS-ie, Monitor zasobów, Usługi (grupy procesów), Procesy, Aktywne połączenia, Otwarte pliki, Pule pamięci
  masowej, Wolumeny, Dyski fizyczne i Urządzenia zewnętrzne. Na liście są tylko sekcje, które udostępnia NAS.
- Wartości odświeżane automatycznie zmieniają się w miejscu, bez przesuwania kursora.
- Procesy pokazują 10 najbardziej obciążających procesów. Wartość procesora powyżej 100% oznacza, że proces używa więcej niż jednego
  rdzenia.
- Aktywne połączenia mają po jednym wierszu na sesję DSM, z jej protokołem, więc jeden komputer może mieć kilka wierszy. „Rozłącz
  sesję” może rozłączyć sesję tego programu, a wtedy tracisz połączenie z NAS-em.
- W sekcji Otwarte pliki kreska w kolumnie Konto albo Host oznacza usługę samego NAS-a.
- Urządzenia zewnętrzne to urządzenia USB, a jeśli NAS je udostępnia, także eSATA. „Wysuń urządzenie” wysuwa zaznaczone.

## Administracja NAS

Sekcje to Konta użytkowników, Grupy i członkostwo, Foldery udostępnione i uprawnienia, Usługi plików, Dzienniki systemowe, Blokowanie
adresów IP i Aktualizacja DSM.

### Konta użytkowników

- Każde konto należy do grupy users; NAS nie pozwala tego zmienić.
- Edytuj zmienia adres e-mail, opis i hasło. Puste pole „Nowe hasło” zostawia obecne hasło.
- Usunięcie konta może sprawić, że jego folder domowy stanie się niedostępny.
- „Generuj hasło” tworzy hasło o długości 16 znaków albo minimum NAS-a, jeśli jest większe, najwyżej 256. Pomija znaki podobne do
  siebie (l, I, O, 0 i 1). Jeśli reguł haseł NAS-a nie da się odczytać, używa małych i wielkich liter, cyfr oraz znaków specjalnych.
- „Hasło nigdy nie wygasa”: gdy pole nie jest zaznaczone, program nie wysyła tego ustawienia i obowiązuje polityka haseł NAS-a.
  Program tej polityki nie odczytuje.
- Jeśli odpowiedź na utworzenie konta zaginie, program ponownie odczytuje listę kont. Nigdy nie tworzy konta drugi raz, „Dodaj do
  brakujących grup” wysyła tylko brakujące członkostwa, a wpisane wartości zostają w oknie.

### Grupy i członkostwo

- „Członkowie” przed otwarciem ponownie odczytuje członków grupy. Jeśli nie dało się ich odczytać, mówi o tym kolumna Członkowie.
- „Członkowie” nie jest dostępne dla grupy users, do której należy każde konto.

### Foldery udostępnione i uprawnienia

- Klucz szyfrowania ustawia się przy tworzeniu folderu. Musi mieć co najmniej 8 znaków, a bez niego folderu nie da się odblokować.
- „Zabroń wyświetlania zawartości”, „Zabroń modyfikowania” i „Zabroń pobierania plików” to zaawansowane uprawnienia folderu w DSM.
  Ustawia się je przy edycji folderu; okno nowego folderu ich nie ma.
- „Limit rozmiaru folderu” ma „Bez limitu”, co usuwa istniejący limit, oraz „Limit podany poniżej”, czyli liczbę całkowitą w MB, GB
  albo TB. Limit jest zapisywany dokładnie w megabajtach (1 GB = 1024 MB). „Bez zmian, NAS nie podał limitu” go nie zmienia.
- „Wartości nieczytelne” wymienia pola, których wartości NAS nie podał czytelnie. Są pokazane jako wyłączone i nie są wysyłane, dopóki
  ich nie zmienisz.

Okno uprawnień:

- „Brak dostępu”, „Odczyt i zapis”, „Tylko odczyt” i „Domyślnie” działają na zaznaczone wiersze. „Domyślnie” usuwa jawne prawo, więc
  zostają tylko prawa odziedziczone z grup.
- Nic nie jest wysyłane, dopóki nie naciśniesz Zapisz.
- „Efektywne na NAS-ie” pokazuje stan ostatnio odczytany z NAS-a, a nie wynik niezapisanych zmian; zmienione wiersze mają dopisek
  „(sprzed zmiany)”. Po zapisie prawa są odczytywane ponownie. Wiersze, które w międzyczasie zmienił ktoś inny, nie są wysyłane.

### Usługi plików

- Każda z czterech usług ma przycisk „Włącz usługę” albo „Wyłącz usługę”. SMB ma też „Ustawienia SMB” (Enter).
- Ustawienia SMB są zapisywane w dwóch krokach: najpierw podstawowe (usługa, grupa robocza, poprzednie wersje, ukrywanie folderów
  i rejestrowanie transferów), potem „Ustawienia zaawansowane”, których 29 pól jest wysyłanych razem.
- „Rejestruj transfery SMB” zapisuje każdą operację na pliku w dzienniku SMB. „Ukryj foldery, których użytkownik nie może otworzyć”
  pokazuje folder tylko kontom, które mają do niego dostęp.
- Zmiana osłabiająca ochronę SMB, na przykład niższy minimalny protokół, otwiera okno „Słabsza ochrona SMB” z listą tego, co osłabia.
  Enter i Esc niczego nie wysyłają, a okno ustawień otwiera się ponownie z wprowadzonymi zmianami; „Zastosuj mimo to” je wysyła.
  Według DSM „Lokalna przeglądarka główna” wyłącza też usypianie dysków i włącza konto gościa bez hasła.
- Wymuszenie szyfrowania SMB odcina klienty, które go nie obsługują, więc program prosi o ponowne naciśnięcie Zachowaj.

### Dzienniki systemowe

- „Szukaj w dzienniku” przeszukuje cały dziennik na NAS-ie po naciśnięciu Enter.
- Poziom filtruje tylko wpisy już wczytane, które przychodzą po 1000 naraz.
- Eksport zapisuje cały dziennik jako CSV albo HTML, nie tylko wyświetlone wpisy.

### Blokowanie adresów IP

- „Dodaj adres” blokuje adres na podaną liczbę dni, od 0 do 2000; 0 blokuje bezterminowo.
- Po Odblokuj automatyczne blokowanie może zablokować adres ponownie.

### Aktualizacja DSM

Główne zasady aktualizacji DSM są w [README.pl.md](../README.pl.md): nie można jej cofnąć ani przerwać, NAS jest niedostępny w czasie
instalacji, a program wysyła polecenie instalacji jeden raz.

- Aktualizacja pochodzi albo z „Sprawdź aktualizację online” i „Pobierz aktualizację na NAS”, albo z pliku wybranego przyciskiem
  „Wybierz plik .pat” i sprawdzonego przez NAS po „Wyślij na NAS i sprawdź”.
- Jeśli DSM odpowie kodem 103, nie pozwala programowi pobrać aktualizacji; pobierz ją w DSM. Jeśli DSM pobrał już aktualizację, program
  to mówi i prosi o zainstalowanie jej w Panelu sterowania DSM, w ustawieniach aktualizacji.
- Program odczytuje cały wynik kontroli DSM, zanim pozwoli na instalację. Jeśli nie potrafi odczytać go w całości, instalacja z programu
  jest zablokowana; zainstaluj aktualizację w Panelu sterowania DSM, w ustawieniach aktualizacji. „Ponów kontrolę DSM” odczytuje wynik
  ponownie, bez ponownego wysyłania pliku.
- Okno „Zainstalować tę aktualizację?” podaje skutki aktualizacji, w tym wersję zainstalowaną i źródło aktualizacji. Zaznacz pole
  „Przeczytałem skutki”, a potem naciśnij „Zainstaluj i uruchom ponownie”.
- „Zatrzymaj śledzenie” przestaje sprawdzać NAS; instalacja trwa dalej. „Sprawdź wynik aktualizacji” odczytuje później wersję DSM i stan
  NAS-a; nigdy nie wysyła ponownie polecenia instalacji. „Wstrzymaj odświeżanie widoku” wstrzymuje tylko wyświetlany tekst; śledzenie
  trwa.
- To, że NAS znów odpowiada, nie oznacza jeszcze aktualizacji. Wynik potwierdza dopiero wersja DSM odczytana po restarcie. DSM kończy
  sesje przy restarcie. Po ponownym zalogowaniu do tego samego NAS-a bez zamykania programu wersja jest sprawdzana automatycznie. Konto,
  które nie może odczytać wersji DSM (kod 105), nie pozwala potwierdzić aktualizacji.
- Żadna odpowiedź DSM nie podaje wersji zawartej w pliku .pat. Po restarcie program podaje wersję NAS-a bez potwierdzenia, że to wersja
  z pliku.
- Program próbuje połączyć się z NAS-em co 15 do 60 sekund, czeka na restart do 20 minut i kończy śledzenie po 60 minutach. DSM może
  przyjmować zapytania dopiero kilka minut po restarcie. Pobieranie przez NAS jest śledzone, dopóki przez 15 minut nie ma postępu, ale
  najwyżej 3 godziny; samo pobieranie nie jest zatrzymywane.
- Jeśli po aktualizacji certyfikat zostanie odrzucony, DSM mógł w czasie aktualizacji utworzyć nowy certyfikat. Śledzenie się kończy,
  a wersja jest sprawdzana po następnym zalogowaniu.
- Po zamknięciu okna w czasie śledzenia aktualizacji śledzenie trwa w tle. Jego stan jest w polu „Stan sesji” i w sekcji Aktualizacja
  DSM, a wynik jest ogłaszany i zapisywany w historii zdarzeń.
- Zamknięcie okna w czasie wysyłania pliku, pobierania przez NAS albo kontroli DSM wymaga potwierdzenia. Zatrzymuje wysyłanie i śledzenie
  pobierania; pobieranie na NAS-ie trwa dalej.

## Centrum pakietów

Okno ma dwie karty, Zainstalowane i Katalog pakietów. Każda lista działa na jednym pakiecie naraz, a Enter otwiera Szczegóły.

- Odśwież na karcie Katalog pakietów prosi DSM o ponowne wczytanie katalogu. Konto bez uprawnień administratora nie widzi katalogu.
- Pakiet z katalogu instaluje się przyciskiem „Zainstaluj i uruchom” albo „Zainstaluj bez uruchamiania”.
- Pakiety wymagane są instalowane i uruchamiane najpierw. Plan instalacji pokazuje dokładnie kroki wysyłane do NAS-a, w tej kolejności.
  Każdy krok jest wysyłany raz. Jeśli krok się nie uda, pakiety zainstalowane przed nim zostają, a kolejne kroki nie są rozpoczynane.
- Pakiet ze źródła zewnętrznego publikuje jego wydawca i Synology go nie weryfikuje. Dodanie źródła w oknie „Źródła pakietów” niczego
  nie instaluje.
- Program prosi DSM o sprawdzenie podpisu kodu każdego pakietu, a DSM może odrzucić pakiet bez podpisu. „Pomiń weryfikację podpisu” jest
  dostępne tylko dla pakietów ze źródeł zewnętrznych i dla pliku SPK. Zgoda dotyczy jednej operacji i tylko wymienionych pakietów;
  pakiety Synology z tego samego planu są nadal sprawdzane. Suma MD5 z katalogu wykrywa uszkodzone pobranie; nie dowodzi pochodzenia
  pliku.
- Jeśli DSM odrzuci pakiet, gdy kontrola była żądana, program nie zakłada, że pakiet nie ma podpisu, i niczego nie powtarza.
- „Instaluj z pliku SPK” najpierw wysyła plik. Pominięcie kontroli podpisu jest potem osobnym potwierdzeniem, a po anulowaniu wysłany
  plik jest usuwany z NAS-a.
- Aktualizuj pobiera, instaluje i ponownie uruchamia pakiet, co może potrwać kilka minut.
- „Aktualizuj wszystkie” aktualizuje pakiety, które mają nowszą wersję w katalogu Synology, po kolei, każdy dokładnie do wersji z listy.
  Pakiet wymagający dodatkowych pakietów jest pomijany; zaktualizuj go osobno. Niepowodzenie jednego nie zatrzymuje pozostałych.
- Potwierdzenie Odinstaluj mówi, że dane pakietu w folderach udostępnionych mogą zostać. Jeśli DSM zadaje pytania przed odinstalowaniem,
  wstępnie zaznaczone są tylko odpowiedzi oznaczone przez DSM jako domyślne, a program wysyła dokładnie pokazane odpowiedzi; opcje
  niewybrane są wysyłane jako „nie”. Odinstalowanie zaczyna się dopiero po drugim potwierdzeniu. Jeśli DSM rysuje pytania własnym kodem,
  program nie odinstalowuje pakietu; użyj DSM.
- Program odrzuca plan, którego nie może wykonać dokładnie: na przykład gdy pakiet wymagany ma kilka wpisów w katalogu, gdy trzeba by
  zmienić zainstalowany pakiet albo gdy stan pakietu zmienił się w międzyczasie. Jeśli DSM przygotował inny plik dla tego samego pakietu,
  zwykle trwa w DSM inna instalacja tego pakietu; najpierw ją tam dokończ.
- Pakietu oznaczonego „Nieobsługiwany już przez DSM” nie da się naprawić. Odinstaluj go albo poszukaj wersji dla swojego DSM.
- W katalogu kreska w kolumnie „Wersja zainstalowana” oznacza pakiet niezainstalowany.
- „Zatrzymaj w programie” w czasie instalacji z katalogu kończy śledzenie. Jeśli pakiet jest jeszcze pobierany, pobieranie może trwać na
  NAS-ie, ale pakiet nie zostanie zainstalowany.

Ustawienia Centrum pakietów:

- Każda zmiana jest zapisywana od razu.
- Automatyczne aktualizacje są wyłączone, obejmują ważne wersje, najnowsze wersje albo są ustawiane dla każdego pakietu osobno.
  „Automatyczna aktualizacja” w menu podręcznym pakietu ustawia ten pakiet i przełącza tryb na „Pakiet po pakiecie”.
- „Pokazuj wersje beta” przełącza kanał aktualizacji między wersjami beta a stabilnymi.

## Container Manager

Karty zależą od tego, co udostępnia NAS: Kontenery, Projekty Compose, Obrazy, Rejestry, Sieci i Dziennik.

### Kontenery

- „Wymuś zatrzymanie” zatrzymuje uruchomiony kontener od razu, bez czasu na dokończenie pracy. „Resetuj” odtwarza kontener z jego
  ustawień i zostawia go zatrzymanego; dane w kontenerze poza zamontowanymi folderami są tracone. Usuń zostawia dane w zamontowanych
  folderach.
- „Duplikuj” tworzy zatrzymaną kopię; jej porty NAS-a wybiera Docker, żeby nie kolidowały z oryginałem.
- „Eksportuj ustawienia” zapisuje ustawienia kontenera jako plik w folderze na NAS-ie.
- Ustawienia zmieniają nazwę, „Ogranicz pamięć” (w MB) i „Uruchamiaj automatycznie ponownie”.
- Nowy kontener powstaje z obrazu, który jest już na NAS-ie. Puste pole Polecenie oznacza polecenie obrazu. Port NAS-a 0 pozwala
  Dockerowi wybrać port przy uruchomieniu kontenera, a port NAS-a można opublikować tylko raz dla danego protokołu. Ścieżka w kontenerze
  musi być bezwzględna. Nazwa zmiennej ze spacjami na początku albo na końcu jest odrzucana, a nie przycinana.
- „Ukryj wartość” przy zmiennej środowiskowej zmienia pole w pole hasła, więc czytnik ekranu nie odczytuje znaków. Do NAS-a trafia
  ta sama wartość. Domyślnie opcja jest wyłączona.
- „Uruchamiaj automatycznie ponownie” uruchamia kontener ponownie po jego zatrzymaniu i po restarcie NAS-a.

### Terminal

- Terminal otwiera powłokę (/bin/sh) w zaznaczonym, uruchomionym kontenerze. Enter wykonuje polecenie, a jego wynik trafia do pola
  „Historia poleceń i wynik”.
- Gdy kursor jest na końcu historii, nowe wiersze są śledzone. W każdym innym miejscu kursor, zaznaczenie i widoczny fragment się nie
  zmieniają.
- „Wstrzymaj odświeżanie widoku” wstrzymuje tylko historię; wynik jest nadal zbierany, do 2000 wierszy.
- Jeśli program nie potwierdził wyłączenia echa, polecenia mogą pojawiać się w wyniku dwukrotnie.
- Zamknięcie okna prosi NAS o zakończenie sesji terminala. Procesy działające w tle w kontenerze mogą działać dalej.
- DSM przyjmuje terminal tylko z adresu, który uznaje za własny; połącz się adresem, którego używasz w przeglądarce.
- Terminal nie ma własnego pytania o certyfikat. Jeśli certyfikat zostanie odrzucony, zamknij terminal, odśwież listę kontenerów (F5)
  i zaakceptuj certyfikat tam.

### Projekty, obrazy, rejestry, sieci i dziennik

- „Uruchom (up)” uruchamia projekt Compose, „Przebuduj (build)” odtwarza jego kontenery z pliku compose, a „Wyczyść (down)” zatrzymuje
  i usuwa jego kontenery, ale zostawia plik compose i folder. Szczegóły pokazują informacje o projekcie i plik compose.
- W Szczegółach Zapisz zapisuje plik compose bez przebudowy, a „Zapisz i przebuduj” zapisuje go i przebudowuje projekt.
- Nowy projekt nadpisuje plik compose, który już jest w jego folderze, tekstem z edytora, chyba że wybierzesz „Użyj istniejącego
  pliku”. Plik z komputera musi być w kodowaniu UTF-8.
- „Pobierz obraz” pobiera z aktywnego rejestru; pusty tag oznacza latest. Aktualizuj pobiera nowszą wersję zaznaczonego obrazu;
  kontenery zachowują starą wersję, dopóki nie zostaną odtworzone. Zatrzymanie okna postępu kończy tylko śledzenie.
- „Szukaj obrazu” przeszukuje aktywny rejestr. Jeśli rejestr nie ma wyszukiwania, pobierz obraz po nazwie na karcie Obrazy.
- Eksport i import obrazów domyślnie używają folderu /docker.
- Program nigdy nie pokazuje hasła rejestru. Puste hasło przy edycji zostawia obecne.
- Sieć z ręcznym adresowaniem IPv4 wymaga podsieci i zakresu adresów IP w notacji CIDR oraz adresu bramy; zakres i brama muszą leżeć
  w podsieci. „Zarządzaj kontenerami” wybiera kontenery podłączone do zaznaczonej sieci.
- Karta Dziennik wyszukuje na NAS-ie i pokazuje najwyżej 1000 zdarzeń. Eksport i „Wyczyść dziennik” dotyczą całego dziennika wszystkich
  kontenerów.

## Download Station

- „Dodaj pobranie” przyjmuje adres pliku albo link magnet; „Dodaj plik torrent” wysyła plik .torrent z tego komputera. Puste pole
  „Folder docelowy” oznacza domyślny folder Download Station.
- „Wstrzymaj pobranie” i „Wznów pobranie” pomijają zaznaczone pobrania, których polecenie nie dotyczy, a pole stanu podaje, ile
  pominięto.
- Usuń najpierw pyta i usuwa z Download Station wszystkie zaznaczone pobrania; pobrane już pliki zostają. Drugim wyborem w tym pytaniu
  jest „Usuń i oznacz jako ukończone”.

## USB Copy

- Główne przyciski to Uruchom, „Zatrzymaj kopiowanie”, „Ustawienia zadania” i „Utwórz zadanie”. Pozostałe polecenia, takie jak „Filtr
  plików”, Dziennik i „Usuń zadanie”, są w menu „Akcje”.
- Zadania nie można edytować, gdy czeka, kopiuje albo jest anulowane.
- „Utwórz zadanie” oferuje trzy kierunki: „Import danych z urządzenia USB”, „Eksport danych na urządzenie USB” i „Import zdjęć
  i filmów”.
- Nazwa zadania ma od 1 do 64 znaków. W trybie „Wiele wersji” zadanie przechowuje od 1 do 65 535 wersji (domyślnie 256). Dziennik zadania
  przechowuje od 5 do 100 000 wpisów.
- Zadanie w trybie Lustro usuwa z miejsca docelowego pliki, których nie ma już w źródle, a „Usuń pliki źródłowe po skopiowaniu” usuwa
  pliki źródłowe po ich skopiowaniu. Takie zadanie pyta przed uruchomieniem. Jeśli program nie rozpoznaje trybu kopiowania albo tego
  ustawienia, prosi, żeby najpierw sprawdzić zadanie w DSM.
- Edytor ustawień zapisuje naraz wszystkie pola zadania. Dlatego zadanie z ustawieniem, którego program nie rozpoznaje, nie otwiera
  edytora; zmień je w DSM.
- „Usuń zadanie” usuwa zadanie razem z ustawieniami i historią. Zadania domyślnego nie można usunąć.
- Data odniesienia harmonogramu ma postać RRRR/MM/DD.
- „Uwzględnij inne typy plików” obejmuje każdy typ spoza kategorii Audio, Wideo, Obraz i Dokument.
- „Wolumen repozytorium” zawiera bazę danych USB Copy i wersje. W czasie jego przenoszenia USB Copy może być niedostępne.

## Hyper Backup

- „Anuluj kopię” zostawia częściową wersję oznaczoną jako anulowana.
- Przebieg jest zgłaszany jako udany tylko wtedy, gdy NAS zapisał udaną wersję. Kolumna „Ostatni przebieg” dotyczy przebiegów
  zaobserwowanych w tej sesji.
- Wersje pokazują wersje zaznaczonego zadania, a „Przeglądaj i przywróć” otwiera jedną z nich.
- „Przywróć do” kopiuje zaznaczony element do wybranego folderu; oryginały zostają. „Przywróć w oryginalnym miejscu” przywraca go tam,
  gdzie był.
- „Pobierz plik” (Ctrl+Shift+D) zapisuje plik z kopii zapasowej na tym komputerze. Folderów i uszkodzonych plików nie można pobrać.

## Menedżer maszyn wirtualnych

- „Zamknij system” prosi system operacyjny maszyny o zamknięcie. „Uruchom ponownie” robi to samo, czeka do 3 minut na zatrzymanie
  maszyny i uruchamia ją ponownie; jeśli maszyna się nie zatrzyma, użyj „Wymuś wyłączenie”.
- „Wymuś wyłączenie” wyłącza maszynę bez zamknięcia jej systemu operacyjnego, więc dane mogą zostać utracone.
- Kod 402 przy wczytywaniu listy zwykle oznacza, że Virtual Machine Manager nie przeszedł pierwszego uruchomienia; otwórz go w DSM.

## Surveillance Station

- „Rozpocznij nagrywanie” i „Zatrzymaj nagrywanie” sterują nagrywaniem ręcznym zaznaczonej kamery.
- Wyłączona kamera przestaje nagrywać i jest niedostępna, dopóki jej nie włączysz.
- „Zrzut z kamery” (Enter) pokazuje bieżący obraz jednej zaznaczonej kamery.
