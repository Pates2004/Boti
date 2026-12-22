import argparse
import getpass
import http.client
import ipaddress
import json
import logging
import re
import secrets
import socket
import ssl
import time
from pathlib import Path


ROOT = Path(__file__).resolve().parent
WINDOWS_PORT = 47839
MAX_COMMAND_AGE = 90
COMMAND_LABELS = {
    "/on": "Uruchom komputer przez Wake-on-LAN",
    "/off": "Zamknij Windows",
    "/status": "Sprawdź, czy Windows odpowiada",
    "/sleep": "Uśpij komputer",
    "/wake": "Wybudź komputer przez Wake-on-LAN",
    "/restart": "Uruchom Windows ponownie",
}
POWER_ACTIONS = {
    "/off": ("/shutdown", "zamknięcia"),
    "/restart": ("/restart", "ponownego uruchomienia"),
    "/sleep": ("/sleep", "uśpienia"),
}
SLEEP_FAILED_HEADER = "X-Boti-Sleep-Failed"


class TelegramError(Exception):
    def __init__(self, code):
        super().__init__(f"Telegram zwrócił błąd {code}.")
        self.code = code


class Telegram:
    def __init__(self, token):
        if not isinstance(token, str) or not re.fullmatch(r"[0-9]+:[A-Za-z0-9_-]+", token):
            raise ValueError("Token Telegrama ma nieprawidłowy format.")
        self.token = token

    def call(self, method, **data):
        connection = http.client.HTTPSConnection("api.telegram.org", timeout=40)
        try:
            connection.request(
                "POST",
                f"/bot{self.token}/{method}",
                json.dumps(data),
                {"Content-Type": "application/json"},
            )
            response = connection.getresponse()
            payload = json.load(response)
            if not payload.get("ok"):
                raise TelegramError(payload.get("error_code", response.status))
            return payload["result"]
        finally:
            connection.close()

    def updates(self, offset=None, timeout=0):
        params = {"timeout": timeout, "allowed_updates": ["message"]}
        if offset is not None:
            params["offset"] = offset
        return self.call("getUpdates", **params)


def private_message(update):
    message = update.get("message", {})
    chat = message.get("chat", {})
    sender = message.get("from", {})
    if (
        chat.get("type") == "private"
        and type(chat.get("id")) is int
        and chat["id"] > 0
        and sender.get("id") == chat["id"]
        and not sender.get("is_bot")
    ):
        return message
    return None


def valid_chat_id(chat_id):
    return type(chat_id) is int and 0 < chat_id < 2**52


def get_command(update, chat_id, username, now):
    message = private_message(update)
    if message is None or message["chat"]["id"] != chat_id:
        return None
    if not 0 <= now - message["date"] <= MAX_COMMAND_AGE:
        return None
    command, separator, addressee = message.get("text", "").strip().partition("@")
    if separator and addressee.lower() != username.lower():
        return None
    return command if command in COMMAND_LABELS else None


def find_chat_id(telegram):
    challenge = f"BOTI-{secrets.token_hex(4)}"
    print(f"Wyślij teraz do Boti w prywatnym czacie wiadomość {challenge}")
    deadline = time.monotonic() + 120
    offset = None
    while time.monotonic() < deadline:
        for update in telegram.updates(offset, timeout=5):
            offset = update["update_id"] + 1
            message = private_message(update)
            if message and message.get("text") == challenge:
                return message["chat"]["id"]
    raise ValueError("Minął czas oczekiwania na wiadomość w Telegramie.")


def configure_telegram():
    token = getpass.getpass("Wklej token od BotFather i naciśnij Enter: ").strip()
    telegram = Telegram(token)
    bot = telegram.call("getMe")
    print(f"Połączono z botem @{bot['username']}.")
    raw_id = input("Wpisz swój prywatny Chat ID lub naciśnij Enter, żeby go odczytać: ").strip()
    if not raw_id:
        chat_id = find_chat_id(telegram)
        print(f"Twój prywatny Chat ID to {chat_id}.")
        raw_id = input("Wpisz ten Chat ID, żeby przyznać dostęp: ").strip()
        if raw_id != str(chat_id):
            raise ValueError("Wpisany Chat ID różni się od odczytanego.")
    if not raw_id.isascii() or not raw_id.isdecimal() or not valid_chat_id(int(raw_id)):
        raise ValueError("Wpisz dodatni, liczbowy identyfikator prywatnego czatu.")

    destination = ROOT / "telegram.json"
    temporary = destination.with_suffix(".tmp")
    temporary.write_text(
        json.dumps({"token": token, "chat_id": int(raw_id)}, indent=2) + "\n",
        encoding="utf-8",
    )
    temporary.replace(destination)
    print(f"Zapisano ustawienia w {destination}.")


def send_wake_packet(broadcast, mac):
    packet = b"\xff" * 6 + mac * 16
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
        sender.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
        for attempt in range(3):
            if attempt:
                time.sleep(0.1)
            sender.sendto(packet, (broadcast, 9))


class WindowsComputer:
    def __init__(self, settings):
        self.host = str(ipaddress.IPv4Address(settings["host"]))
        self.broadcast = str(ipaddress.IPv4Address(settings["broadcast"]))
        self.mac = bytes.fromhex(settings["mac"].replace("-", "").replace(":", ""))
        if len(self.mac) != 6:
            raise ValueError("Adres MAC musi zawierać sześć bajtów.")
        self.secret = settings["secret"]
        if not re.fullmatch(r"[A-Za-z0-9_-]{43}", self.secret):
            raise ValueError("Nieprawidłowy klucz dostępu do pomocnika Windows.")
        self.tls = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        self.tls.load_verify_locations(cadata=settings["certificate"])

    def request(self, method, path):
        connection = http.client.HTTPSConnection(
            self.host, WINDOWS_PORT, timeout=6, context=self.tls
        )
        try:
            connection.request(method, path, headers={"Authorization": f"Bearer {self.secret}"})
            response = connection.getresponse()
            return response.status, response.getheader(SLEEP_FAILED_HEADER) == "1"
        finally:
            connection.close()

    def execute(self, command):
        if command in ("/on", "/wake"):
            try:
                send_wake_packet(self.broadcast, self.mac)
            except OSError:
                logging.warning("Błąd wysyłania pakietów WoL.")
                return "Nie udało się potwierdzić wysłania pakietu Wake-on-LAN."
            return "Wysłałem pakiet Wake-on-LAN. Za chwilę sprawdź /status."

        path, action = POWER_ACTIONS.get(command, ("/status", None))
        try:
            code, sleep_failed = self.request("POST" if action else "GET", path)
        except ssl.SSLCertVerificationError:
            return "Błąd zabezpieczenia połączenia z pomocnikiem Windows. Sprawdź konfigurację."
        except (OSError, http.client.HTTPException):
            if action:
                return f"Brak potwierdzenia {action} od Windows. Sprawdź /status."
            return "Brak odpowiedzi z Windows. Komputer może być uśpiony, wyłączony lub niedostępny."

        if code == 200 and command == "/status":
            if sleep_failed:
                return "Windows odpowiada. Ostatnia próba uśpienia się nie powiodła."
            return "Komputer jest włączony. Windows odpowiada."
        if code == 202:
            if command == "/sleep":
                return "Pomocnik rozpoczął próbę uśpienia. Do wznowienia użyj /wake."
            if action:
                return f"Windows przyjął polecenie {action}."
        if code == 409 and command == "/sleep":
            return "Uśpienie jest niedostępne na tym komputerze."
        if code == 403:
            return "Pomocnik Windows odrzucił dostęp. Sprawdź konfigurację."
        if code == 404 and command in ("/sleep", "/restart"):
            return "Zaktualizuj pomocnika Boti w Windows, aby użyć tego polecenia."
        if code == 503 and action:
            return f"Nie udało się zlecić {action} w Windows."
        if code == 504 and action:
            return f"Brak potwierdzenia {action} od Windows. Sprawdź /status."
        return "Pomocnik Windows zwrócił nieoczekiwaną odpowiedź."


def serve(telegram, computer, chat_id):
    username = telegram.call("getMe")["username"]
    telegram.call("setMyCommands", commands=[
        {"command": command[1:], "description": label}
        for command, label in COMMAND_LABELS.items()
    ])
    pending = telegram.updates(offset=-1)
    offset = pending[-1]["update_id"] + 1 if pending else None
    logging.info("Boti działa jako @%s.", username)
    while True:
        try:
            updates = telegram.updates(offset, timeout=25)
            if not updates:
                offset = None
                continue
            for update in updates:
                offset = update["update_id"] + 1
                command = get_command(update, chat_id, username, time.time())
                if command:
                    reply = computer.execute(command)
                    telegram.call("sendMessage", chat_id=chat_id, text=reply)
        except TelegramError as error:
            if error.code in (401, 404, 409):
                raise
            logging.warning("%s Ponawiam połączenie za 10 sekund.", error)
            time.sleep(10)
        except (OSError, http.client.HTTPException, json.JSONDecodeError):
            logging.warning("Problem z połączeniem z Telegramem. Ponawiam za 10 sekund.")
            time.sleep(10)


def main():
    parser = argparse.ArgumentParser(description="Boti")
    parser.add_argument("--configure-telegram", action="store_true")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(message)s")
    try:
        if args.configure_telegram:
            configure_telegram()
            return 0

        settings = json.loads((ROOT / "telegram.json").read_text(encoding="utf-8-sig"))
        chat_id = settings["chat_id"]
        if not valid_chat_id(chat_id):
            raise ValueError("W telegram.json wpisz dodatni liczbowy Chat ID prywatnego czatu.")
        windows_settings = json.loads((ROOT / "windows.json").read_text(encoding="utf-8-sig"))
        serve(Telegram(settings["token"]), WindowsComputer(windows_settings), chat_id)
    except FileNotFoundError as error:
        logging.error("Brakuje pliku %s. Wykonaj kroki instalacji z instrukcji.", Path(error.filename).name)
        return 1
    except TelegramError as error:
        logging.error("%s Sprawdź token, webhook i czy działa tylko jedna instancja Boti.", error)
        return 1
    except (ValueError, KeyError, TypeError, OSError, http.client.HTTPException):
        logging.error("Błąd ustawień lub połączenia. Sprawdź pliki JSON, certyfikat i dostęp do Telegrama.")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
