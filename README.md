# Boti

[English](README.en.md) · [Pobierz instalator Windows](https://github.com/Pates2004/Boti/releases/latest)

Boti pozwala sterować komputerem z Windows z prywatnego czatu Telegrama. Bot działa na stale włączonym serwerze z TrueNAS, Synology lub Dockerem na Linuksie. Wysyła pakiety Wake-on-LAN w sieci lokalnej i łączy się z pomocnikiem Windows przez HTTPS. Polecenia przyjmuje od użytkownika o wpisanym prywatnym Chat ID.

| Komenda | Działanie |
| --- | --- |
| `/on` | Wysyła Wake-on-LAN, aby uruchomić komputer po pełnym zamknięciu. |
| `/sleep` | Usypia komputer, jeśli Windows obsługuje ten tryb. |
| `/wake` | Wysyła ten sam pakiet Wake-on-LAN, aby wznowić sesję po uśpieniu. |
| `/off` | Prosi Windows o pełne zamknięcie. |
| `/restart` | Prosi Windows o ponowne uruchomienie. |
| `/status` | Sprawdza, czy pomocnik w Windows odpowiada. |

## Zainstaluj pomocnika w Windows

1. Pobierz i uruchom instalator Windows x64 z sekcji [Releases](https://github.com/Pates2004/Boti/releases). Zostaw `C:\Program Files\Boti Windows` lub wybierz osobny folder na lokalnym dysku NTFS, np. `D:\Boti Windows`. Aplikacja wymaga [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0).
2. W Telegramie wyślij `/newbot` do [BotFather](https://t.me/BotFather). Wybierz nazwę bota i skopiuj jego token.
3. Otwórz **Boti → Ustawienia**. Wpisz token i własny prywatny **Chat ID**. Przycisk **Odczytaj Chat ID** pozwala ustalić identyfikator przez wysłanie wskazanej wiadomości w prywatnym czacie z botem.
4. W polu **Adres serwera** wpisz adres IPv4 komputera lub urządzenia, na którym uruchomisz kontener. Wybierz podłączoną kartę **Ethernet** po modelu urządzenia i nazwie połączenia wykrytych w Windows. W polu **Ścieżka folderu na serwerze** wpisz pełną ścieżkę w systemie serwera, np. `/mnt/tank/boti` dla TrueNAS, `/volume1/docker/boti` dla Synology albo `/srv/boti` dla Linuksa.
5. Zapisz ustawienia. Możesz osobno włączyć start usługi wraz z Windowsem i start ikony zasobnika po zalogowaniu. Wybierz **Eksportuj pliki serwera** i zapisz eksport do prywatnego folderu.

Eksport zawiera `bot.py`, `telegram.json`, `windows.json` i `compose.yaml`. Pliki JSON zawierają dane dostępowe. Przechowuj je w prywatnym folderze na serwerze i poza repozytorium. Użytkownik kontenera musi móc odczytać trzy pliki montowane w `/app` i wejść do ich katalogu.

Komputer z Windows i serwer połącz w tej samej podsieci IPv4. Użyj kabla Ethernet i stałych adresów, np. rezerwacji DHCP. Pomocnik Windows dopuszcza połączenie ze skonfigurowanego adresu serwera na TCP 47839. Kontener wysyła pakiety WoL na UDP 9 i łączy się wychodząco z Telegramem przez HTTPS. Zachowaj `network_mode: host` w Compose. [Sieć hosta w Dockerze](https://docs.docker.com/engine/network/drivers/host/)

## TrueNAS SCALE 24.10 lub nowszy

1. W **Datasets** utwórz prywatny dataset, którego ścieżkę podałeś w Boti. Skopiuj do niego `bot.py`, `telegram.json` i `windows.json`, np. przez prywatny udział SMB.
2. Jeśli używasz Apps pierwszy raz, wybierz pulę aplikacji. Przejdź do **Apps → Discover Apps → menu z trzema kropkami → Install via YAML**.
3. Nazwij aplikację `boti`, wklej całą zawartość wyeksportowanego `compose.yaml` do **Custom Config** i zapisz. Sprawdź log aplikacji po uruchomieniu. [Instalacja aplikacji przez YAML](https://apps.truenas.com/managing-apps/installing-custom-apps/)

## Synology DSM z Container Managerem

1. Zainstaluj **Container Manager** z **Package Center** na obsługiwanym modelu NAS. W **File Station** utwórz prywatny folder projektu, np. `docker/boti`. Ma odpowiadać ścieżce na woluminie podanej w Windows, np. `/volume1/docker/boti`.
2. Skopiuj do folderu `bot.py`, `telegram.json` i `windows.json`. Konto usługi kontenera potrzebuje dostępu do odczytu. Do kopiowania użyj własnego konta DSM.
3. Otwórz **Container Manager → Project → Create**. Nazwa projektu to `boti`. W **Path** wskaż utworzony folder. Jako **Source** prześlij wyeksportowany plik Compose. Gdy DSM wymaga nazwy `docker-compose.yml`, zmień nazwę lokalnego pliku eksportu przed przesłaniem.
4. Zakończ kreator i uruchom projekt. Boti komunikuje się przez Telegram, więc etap portalu Web Station możesz pominąć. Log znajdziesz w szczegółach kontenera. [Projekty w Container Manager](https://kb.synology.com/en-global/DSM/help/ContainerManager/docker_project)

## Docker Compose na Linuksie

Utwórz prywatny katalog pod ścieżką wybraną w Boti, np. `/srv/boti`. Skopiuj do niego wszystkie cztery pliki eksportu. Na hoście z Docker Engine i Docker Compose uruchom poniższe polecenia, dostosowując ścieżkę.

```sh
cd /srv/boti
docker compose config -q
docker compose up -d
docker compose logs -f boti
```

`Ctrl+C` kończy podgląd logu. Kontener działa dalej. Po podmianie samych plików konfiguracji uruchom `docker compose restart boti`. Po zmianie YAML użyj `docker compose up -d`. [Docker Compose](https://docs.docker.com/compose/gettingstarted/)

## Sprawdź działanie

- Gdy komputer jest włączony, wyślij `/status`. Odpowiedź potwierdza drogę Telegram → serwer → pomocnik Windows. Możesz też wysłać `/on` bez wyłączania komputera i sprawdzić, czy bot potwierdzi wysłanie pakietu.
- Przy pierwszym teście fizycznym zapisz pracę i zapewnij sobie dostęp do przycisku zasilania. Użyj `/off`, zaczekaj na pełne zamknięcie, następnie wyślij `/on` i sprawdź `/status`. Uśpienie zależy od sprzętu i Windows. Boti zgłasza brak dostępnego uśpienia. Wybudzanie po pełnym zamknięciu zależy od firmware, karty i sieci.
- W menu zasobnika znajdziesz stan, log, ustawienia, restart i zatrzymanie **pomocnika Windows**. Log bota Telegrama jest na serwerze. Uruchom jedną instancję kontenera dla danego tokena.
- Przy błędzie instalacji odszukaj najnowszy plik `Setup Log*.txt` w `%TEMP%`. Instalator zapisuje tam szczegóły zgłoszone przez Windows.
- Przy aktualizacji kreator podpowiada bieżący folder. Jeśli wybierzesz inny, instalator przeniesie profil z certyfikatem i kluczem pomocnika. Zwykła deinstalacja pozostawia profil na wypadek ponownej instalacji. Przy tej samej adresacji dotychczasowe pliki serwera działają z nowym pomocnikiem. Po zmianie adresu serwera, adresu Windows lub danych Telegrama zapisz ustawienia, wyeksportuj pliki ponownie i zastosuj ten eksport na serwerze.

[Instrukcja w formacie TXT](readme.txt)

## Budowa ze źródeł

Potrzebujesz Windows x64, SDK .NET 10, Pythona 3.11 z PyInstallerem i pywin32 oraz kompilatora Inno Setup z polskim plikiem językowym. Z katalogu repozytorium wykonaj w PowerShellu:

```powershell
python -m pip install PyInstaller==6.22.3 pywin32==312
.\windows\installer\Build.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

Gotowy instalator trafi do `Installfiles`. Parametr `-WorkDirectory` pozwala wskazać katalog roboczy. Kod konfiguratora jest w `windows/desktop`, usługi w `windows/service.py` i `windows/agent.py`, a bota i wspólny szablon Compose znajdziesz w `truenas`. [Informacje o komponentach zewnętrznych](THIRD_PARTY_NOTICES.md)

Testy ścieżek i migracji uruchom poleceniem `dotnet run --project tests/Boti.InstallationChecks.csproj -- <pusty-katalog-na-dane-testowe>`. Używają fikcyjnego profilu, bez zmieniania usług Windows.
