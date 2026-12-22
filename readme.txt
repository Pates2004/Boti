Boti — instalacja i konfiguracja
===============================

Windows: zainstaluj pomocnika i ustaw połączenie w oknie Boti.
Serwer: wgraj pliki wyeksportowane z konfiguratora i uruchom kontener.

1. Zainstaluj Boti w Windows
---------------------------
Uruchom instalator Boti dla Windows x64 z sekcji Releases. W kreatorze
możesz zostawić C:\Program Files\Boti Windows albo wybrać inny osobny
folder na lokalnym dysku NTFS, np. D:\Boti Windows. Przy aktualizacji
kreator podpowie dotychczasową ścieżkę. Na końcu wybierz „Otwórz Boti”.
Ustawienia otworzysz też z menu Start albo z menu ikony zasobnika.

Boti wymaga .NET Desktop Runtime 10 x64. Jeśli środowiska brakuje,
Windows wyświetli standardowe okno z odnośnikiem do pobrania.
Dane aplikacji i dziennik znajdują się w wybranym folderze instalacji.

2. Wpisz ustawienia
-------------------
W Telegramie otwórz https://t.me/BotFather i wyślij /newbot. Nadaj nazwę
botowi, wybierz wolną nazwę użytkownika zakończoną na bot i skopiuj token.

W oknie ustawień wpisz:

Token bota — token otrzymany od BotFather. „Sprawdź token” pokaże nazwę bota.
Prywatny Chat ID — własny dodatni identyfikator z Telegrama. Jeśli go
  nie znasz, wybierz „Odczytaj Chat ID” i wyślij pokazaną wiadomość
  w prywatnym czacie z botem. Możesz też wybrać „Importuj telegram.json”.
Adres serwera — adres IPv4 serwera w LAN, np. 192.168.0.50.
  Użyj rzeczywistego adresu TrueNAS, Synology lub hosta Docker.
Karta Ethernet — wybierz podłączoną kartę po modelu urządzenia i nazwie
  połączenia, np. Realtek ... (Ethernet).
Ścieżka folderu na serwerze — pełna ścieżka w systemie serwera,
  np. /mnt/tank/boti, /volume1/docker/boti lub /srv/boti.

Komputer i serwer muszą być w tej samej podsieci IPv4. Podłącz komputer
przez Ethernet. Stałe adresy lub rezerwacje DHCP pozwalają zachować
ustawione połączenie.

„Uruchamiaj usługę wraz z Windowsem” ustawia start pomocnika przed
zalogowaniem. „Pokazuj ikonę po zalogowaniu do Windows” włącza autostart
ikony. Obie opcje możesz ustawić niezależnie.

Kliknij „Zapisz”, a potem „Eksportuj pliki serwera”. Wybierz folder.
Boti zapisze w nim bot.py, telegram.json, windows.json i compose.yaml.
Oba pliki JSON z eksportu zawierają dane dostępowe. Przechowuj je prywatnie.

3. Uruchom Boti na serwerze
-------------------------
Utwórz folder o ścieżce podanej w konfiguratorze. Wgraj do niego bot.py,
telegram.json i windows.json. Konto kontenera musi mieć prawo
odczytu plików i wejścia do folderu. Zachowaj network_mode: host
w wyeksportowanym compose.yaml.

TrueNAS SCALE 24.10 lub nowszy:
  Apps > Discover Apps > menu z trzema kropkami > Install via YAML.
  Nazwij aplikację boti, wklej zawartość compose.yaml do Custom Config
  i zapisz.

Synology DSM z Container Managerem:
  Container Manager > Project > Create. Nazwij projekt boti, wskaż
  katalog projektu i prześlij compose.yaml jako plik źródłowy. Jeśli
  DSM wymaga nazwy docker-compose.yml, zmień nazwę eksportu. Możesz
  pominąć portal Web Station. Uruchom projekt.

Docker Compose na Linuksie:
  Wgraj także compose.yaml do tego samego katalogu. W katalogu
  projektu uruchom docker compose up -d. Log sprawdzisz przez
  docker compose logs -f boti.

4. Zasobnik i próba działania
-----------------------------
Ikona pokazuje nazwę bota z Telegrama. Menu otworzysz prawym przyciskiem
lub używając Win+B, strzałek i klawisza menu.

Stan usługi — pokazuje stan pomocnika Windows.
Pokaż log na żywo — pokazuje dziennik pomocnika Windows.
Ustawienia — otwiera okno konfiguracji.
Uruchom ponownie bota — uruchamia lub restartuje pomocnika Windows.
Zatrzymaj usługę bota — zatrzymuje pomocnika Windows.
Instrukcja — otwiera ten plik.
Zakończ ikonę zasobnika — zamyka samą ikonę. Usługa działa dalej.

Log bota Telegrama znajdziesz na serwerze. Do zmiany ustawień i sterowania
pomocnikiem Windows system może poprosić o zgodę administratora.

Zacznij od /status, gdy Windows działa. /on możesz użyć przy włączonym
komputerze, aby sprawdzić wysłanie pakietu Wake-on-LAN. Do próby fizycznej
zapisz pracę i zapewnij sobie dostęp do przycisku zasilania. Użyj /off,
zaczekaj na pełne zamknięcie, następnie użyj /on i sprawdź /status.
Sprawdź też /restart.

Jeśli Windows udostępnia uśpienie, możesz użyć /sleep i potem /wake.
Przy niedostępnym uśpieniu Boti wyświetli komunikat. /on i /wake wysyłają
ten sam pakiet. Po pełnym zamknięciu komputer uruchamia system od nowa,
a po uśpieniu wznawia sesję, jeśli sprzęt obsługuje wybudzenie.

5. Aktualizacja
---------------
Zainstaluj nowe wydanie nad poprzednim lub wskaż w kreatorze inny
folder. Instalator wykorzysta zachowany profil, przeniesie go w razie
zmiany folderu i przywróci pracę wcześniej uruchomionej usługi.
Przy tych samych adresach i ustawieniach po stronie serwera pozostaw
dotychczasowe pliki. Po instalacji sprawdź /status.

Zwykła deinstalacja pozostawia profil na wypadek ponownej instalacji.
Po zmianie tokena, Chat ID, adresacji lub folderu na serwerze zapisz
i wyeksportuj ustawienia ponownie. Zastosuj eksport i zrestartuj
aplikację na serwerze.

Więcej informacji, źródła i wydania
https://github.com/Pates2004/Boti
