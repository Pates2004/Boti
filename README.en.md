# Boti

[Polski](README.md) · [Download the Windows installer](https://github.com/Pates2004/Boti/releases/latest)

Boti controls a Windows PC from a private Telegram chat. The bot runs on an always-on TrueNAS, Synology, or Linux Docker host. It sends Wake-on-LAN packets on the local network and connects to the Windows helper over HTTPS. It accepts commands from the configured private Telegram chat ID.

| Command | Action |
| --- | --- |
| `/on` | Sends Wake-on-LAN to start the PC after a full shutdown. |
| `/sleep` | Puts the PC to sleep when Windows supports it. |
| `/wake` | Sends the same Wake-on-LAN packet to resume a sleeping PC. |
| `/off` | Requests a full Windows shutdown. |
| `/restart` | Requests a Windows restart. |
| `/status` | Checks whether the Windows helper responds. |

## Install the Windows helper

1. Download and run the Windows x64 installer from [Releases](https://github.com/Pates2004/Boti/releases). Keep `C:\Program Files\Boti Windows` or choose a dedicated folder on a local NTFS drive, such as `D:\Boti Windows`. The application requires the [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Send `/newbot` to [BotFather](https://t.me/BotFather). Choose a bot name and copy its token.
3. Open **Boti → Ustawienia** (Settings). The Windows interface is in Polish. Enter the bot token and your private **Chat ID**. Use **Odczytaj Chat ID** (Find chat ID) to find it by sending the displayed challenge in your private chat with the bot.
4. Under **Adres serwera** (Server address), enter the LAN IPv4 address of the host that will run the container. Choose the connected **Ethernet** adapter by its hardware description and Windows connection name. Under **Ścieżka folderu na serwerze** (Server folder), enter an absolute path on that host, such as `/mnt/tank/boti` on TrueNAS, `/volume1/docker/boti` on Synology, or `/srv/boti` on Linux.
5. Save your settings. Service startup at Windows boot and tray startup after sign-in can be enabled independently. Click **Eksportuj pliki serwera** (Export server files) and choose a private location.

The export contains `bot.py`, `telegram.json`, `windows.json`, and `compose.yaml`. The JSON files contain credentials. Keep them in a private folder on the server and out of version control. The container user needs read access to the three files mounted under `/app` and permission to enter the directory.

Connect Windows over Ethernet and keep both machines on the same IPv4 subnet. Use stable addresses, for example DHCP reservations. The Windows helper allows TCP 47839 from the configured server IP. The container sends Wake-on-LAN over UDP 9 and connects outbound to Telegram over HTTPS. Keep `network_mode: host` in the Compose file. [Docker host networking](https://docs.docker.com/engine/network/drivers/host/)

## TrueNAS SCALE 24.10 or later

1. In **Datasets**, create a private dataset at the path you entered in Boti. Copy `bot.py`, `telegram.json`, and `windows.json` into it, for example using a private SMB share.
2. Choose an application pool if this is your first app. Open **Apps → Discover Apps → three-dot menu → Install via YAML**.
3. Name the app `boti`. Paste the complete exported `compose.yaml` into **Custom Config**, save, and check the app log after startup. [Install a custom app via YAML](https://apps.truenas.com/managing-apps/installing-custom-apps/)

## Synology DSM with Container Manager

1. Install **Container Manager** from **Package Center** on a supported NAS. In **File Station**, create a private project folder such as `docker/boti`. Its absolute volume path must match what you entered in Windows, for example `/volume1/docker/boti`.
2. Copy `bot.py`, `telegram.json`, and `windows.json` into that folder. Ensure the container user has read access. When copying through DSM, use your own account.
3. Go to **Container Manager → Project → Create**. Set the project name to `boti` and select the project folder under **Path**. Upload the exported Compose file as the **Source**. If DSM expects a file named `docker-compose.yml`, rename the local export before uploading it.
4. Finish the wizard and start the project. Boti uses Telegram, so skip the Web Station portal. Find the bot log in the container details. [Projects in Container Manager](https://kb.synology.com/en-global/DSM/help/ContainerManager/docker_project)

## Docker Compose on Linux

Create the private directory at the path selected in Boti, for example `/srv/boti`. Copy all four exported files there. Run the following on a host with Docker Engine and Docker Compose, adjusting the path as needed.

```sh
cd /srv/boti
docker compose config -q
docker compose up -d
docker compose logs -f boti
```

Press `Ctrl+C` to stop following the logs while leaving the container running. When replacing only the configuration files, use `docker compose restart boti`. After editing the YAML, use `docker compose up -d`. [Docker Compose](https://docs.docker.com/compose/gettingstarted/)

## Verify and update

- With the PC switched on, send `/status`. A response verifies the path from Telegram through the server to the Windows helper. Use `/on` while the PC is running to check that the bot can send the wake packet.
- For the first physical test, save your work and stay within reach of the power button. Send `/off`, wait for a full shutdown, then send `/on` and check `/status`. Boti reports when Windows does not support sleep. Wake from full shutdown depends on the firmware, adapter, and network.
- The tray menu shows status and logs for the **Windows helper** and can restart or stop it. The Telegram bot log is on the server. Run one container instance per token.
- If installation fails, find the latest `Setup Log*.txt` file in `%TEMP%`. Setup records the error details reported by Windows there.
- For an update, the wizard suggests the current folder. If you choose a new folder, Setup moves your profile with the helper's certificate and key. A regular uninstall keeps the profile for a future reinstall. With the same network addresses, the existing server files continue to work. If the Windows address, server address, or Telegram credentials change, save again, export a fresh configuration, and apply it on the server.

[Plain-text installation instructions in Polish](readme.txt)

## Build from source

You need Windows x64, the .NET 10 SDK, Python 3.11 with PyInstaller and pywin32, and Inno Setup with the Polish language file. In PowerShell, run these commands from the repository root:

```powershell
python -m pip install PyInstaller==6.22.3 pywin32==312
.\windows\installer\Build.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

The installer is written to `Installfiles`. Use `-WorkDirectory` to select a build directory. The configurator is in `windows/desktop`, the service is in `windows/service.py` and `windows/agent.py`, and `truenas` contains the bot and the shared Compose template. [Third-party notices](THIRD_PARTY_NOTICES.md)

Run the path and migration checks with `dotnet run --project tests/Boti.InstallationChecks.csproj -- <empty-test-data-directory>`. They use a mock profile and leave Windows services untouched.
