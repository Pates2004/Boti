# Boti

Projekt obejmuje bota dla serwera Linux i pomocnika systemu Windows. Bot obsługuje `/on`, `/sleep`, `/wake`, `/off`, `/restart` i `/status` w jednym prywatnym czacie Telegrama.

- [Instrukcja użytkownika](readme.txt) opisuje instalację i kolejność weryfikacji. [README.md](README.md) opisuje układ projektu i budowę.
- Kod Windows Forms jest w `windows/desktop`, usługa w `windows/service.py` korzysta z `windows/agent.py`, a wydanie EXE buduje `windows/installer/Build.ps1`.
- `truenas/bot.py` i `truenas/compose.yaml` wdrażają bota na TrueNAS, Synology lub hoście Docker. Zachowuj zgodność szyfrowanej komunikacji między serwerem a usługą Windows, w tym aktualizację istniejących profili.
- `tests/Boti.InstallationChecks.csproj` sprawdza wybór folderu i zgodność danych po przeniesieniu instalacji przy użyciu fikcyjnego profilu.
- W środowisku roboczym właściciela [audyt i punkt wznowienia](D:/work/Forme/Boti/audit.md) zawierają ustalenia i status prób sprzętowych.
- Testuj polecenia zasilania z zastępczym wykonawcą. Próba sprzętowa wymaga przygotowania stacji do zawieszenia, zamknięcia lub restartu.
