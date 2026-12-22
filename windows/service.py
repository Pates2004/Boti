import argparse
import json
import logging
import ssl
import sys
import tempfile
import threading
from logging.handlers import RotatingFileHandler
from pathlib import Path

import servicemanager
import win32service
import win32serviceutil

from agent import AgentServer, PORT, WindowsPower


SERVICE_NAME = "BotiWindowsAgent"
LOGGER = logging.getLogger("boti.agent")


def load_server(data_dir, power, port=PORT):
    with (data_dir / "settings.json").open(encoding="utf-8-sig") as file:
        settings = json.load(file)
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    # Python's TLS API takes PEM filenames; keep its temporary files inside
    # the same administrator-only directory as the source profile.
    with tempfile.TemporaryDirectory(dir=data_dir) as temporary:
        certificate = Path(temporary) / "certificate.pem"
        private_key = Path(temporary) / "key.pem"
        certificate.write_text(settings["certificate"], encoding="ascii")
        private_key.write_text(settings["privateKey"], encoding="ascii")
        tls.load_cert_chain(certificate, private_key)
    return AgentServer(("0.0.0.0", port), tls, settings["nasIp"], settings["secret"], power)


class BotiService(win32serviceutil.ServiceFramework):
    _svc_name_ = SERVICE_NAME
    _svc_display_name_ = "Boti — pomocnik Windows"

    def __init__(self, arguments):
        super().__init__(arguments)
        self.stopping = threading.Event()

    def SvcStop(self):
        self.ReportServiceStatus(win32service.SERVICE_STOP_PENDING, waitHint=10000)
        self.stopping.set()

    def SvcRun(self):
        app_dir = Path(sys.executable).resolve().parent.parent
        handler = RotatingFileHandler(
            app_dir / "Logs" / "agent.log", maxBytes=256_000, backupCount=2, encoding="utf-8"
        )
        handler.setFormatter(logging.Formatter("%(asctime)s  %(message)s", "%Y-%m-%d %H:%M:%S"))
        LOGGER.addHandler(handler)
        LOGGER.setLevel(logging.INFO)
        try:
            with load_server(app_dir / "Data", WindowsPower()) as server:
                server.timeout = 0.25
                self.ReportServiceStatus(win32service.SERVICE_RUNNING)
                LOGGER.info("Pomocnik Windows nasłuchuje na porcie %s.", PORT)
                while not self.stopping.is_set():
                    server.handle_request()
        except Exception as error:
            LOGGER.error("Błąd usługi (%s).", type(error).__name__)
            raise
        finally:
            LOGGER.info("Pomocnik Windows zakończył pracę.")
            handler.close()
            LOGGER.removeHandler(handler)
        self.ReportServiceStatus(win32service.SERVICE_STOP_PENDING)


def main():
    if len(sys.argv) > 1:
        parser = argparse.ArgumentParser(description="Boti")
        parser.add_argument("--check-runtime", action="store_true", required=True)
        parser.parse_args()
        WindowsPower().supports_sleep()
        return
    servicemanager.Initialize()
    servicemanager.PrepareToHostSingle(BotiService)
    servicemanager.StartServiceCtrlDispatcher()


if __name__ == "__main__":
    main()
