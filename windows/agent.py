import argparse
import ctypes
import hmac
import http.client
import ipaddress
import json
import logging
import os
import re
import ssl
import subprocess
from contextlib import contextmanager
from ctypes import wintypes
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path


ROOT = Path(__file__).resolve().parent
PORT = 47839
TOKEN_QUERY = 0x0008
TOKEN_ADJUST_PRIVILEGES = 0x0020
SE_PRIVILEGE_ENABLED = 0x0002
SLEEP_FAILED_HEADER = "X-Boti-Sleep-Failed"
LOGGER = logging.getLogger("boti.agent")


class BatteryReportingScale(ctypes.Structure):
    _fields_ = [("granularity", wintypes.ULONG), ("capacity", wintypes.ULONG)]


class PowerCapabilities(ctypes.Structure):
    # SYSTEM_POWER_CAPABILITIES layout for Windows 10 and later.
    _fields_ = [
        ("power_button_present", ctypes.c_ubyte),
        ("sleep_button_present", ctypes.c_ubyte),
        ("lid_present", ctypes.c_ubyte),
        ("system_s1", ctypes.c_ubyte),
        ("system_s2", ctypes.c_ubyte),
        ("system_s3", ctypes.c_ubyte),
        ("system_s4", ctypes.c_ubyte),
        ("system_s5", ctypes.c_ubyte),
        ("hiberfile_present", ctypes.c_ubyte),
        ("full_wake", ctypes.c_ubyte),
        ("video_dim_present", ctypes.c_ubyte),
        ("apm_present", ctypes.c_ubyte),
        ("ups_present", ctypes.c_ubyte),
        ("thermal_control", ctypes.c_ubyte),
        ("processor_throttle", ctypes.c_ubyte),
        ("processor_min_throttle", ctypes.c_ubyte),
        ("processor_max_throttle", ctypes.c_ubyte),
        ("fast_system_s4", ctypes.c_ubyte),
        ("hiberboot", ctypes.c_ubyte),
        ("wake_alarm_present", ctypes.c_ubyte),
        ("modern_standby", ctypes.c_ubyte),
        ("disk_spin_down", ctypes.c_ubyte),
        ("hiberfile_type", ctypes.c_ubyte),
        ("modern_standby_connectivity", ctypes.c_ubyte),
        ("reserved", ctypes.c_ubyte * 6),
        ("batteries_present", ctypes.c_ubyte),
        ("batteries_are_short_term", ctypes.c_ubyte),
        ("battery_scale", BatteryReportingScale * 3),
        ("ac_online_wake", ctypes.c_int),
        ("soft_lid_wake", ctypes.c_int),
        ("rtc_wake", ctypes.c_int),
        ("min_device_wake_state", ctypes.c_int),
        ("default_low_latency_wake", ctypes.c_int),
    ]

    def supports_sleep(self):
        return any((self.modern_standby, self.system_s1, self.system_s2, self.system_s3))


class Luid(ctypes.Structure):
    _fields_ = [("low_part", wintypes.DWORD), ("high_part", wintypes.LONG)]


class TokenPrivileges(ctypes.Structure):
    # TOKEN_PRIVILEGES containing one LUID_AND_ATTRIBUTES entry.
    _fields_ = [("count", wintypes.DWORD), ("luid", Luid), ("attributes", wintypes.DWORD)]


@contextmanager
def shutdown_privilege():
    kernel = ctypes.WinDLL("Kernel32", use_last_error=True)
    security = ctypes.WinDLL("Advapi32", use_last_error=True)
    kernel.GetCurrentProcess.argtypes = []
    kernel.GetCurrentProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL
    security.OpenProcessToken.argtypes = [
        wintypes.HANDLE, wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE)
    ]
    security.OpenProcessToken.restype = wintypes.BOOL
    security.LookupPrivilegeValueW.argtypes = [
        wintypes.LPCWSTR, wintypes.LPCWSTR, ctypes.POINTER(Luid)
    ]
    security.LookupPrivilegeValueW.restype = wintypes.BOOL
    security.AdjustTokenPrivileges.argtypes = [
        wintypes.HANDLE, wintypes.BOOL, ctypes.POINTER(TokenPrivileges), wintypes.DWORD,
        ctypes.POINTER(TokenPrivileges), ctypes.POINTER(wintypes.DWORD),
    ]
    security.AdjustTokenPrivileges.restype = wintypes.BOOL

    token = wintypes.HANDLE()
    if not security.OpenProcessToken(
        kernel.GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, ctypes.byref(token)
    ):
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        requested = TokenPrivileges(count=1, attributes=SE_PRIVILEGE_ENABLED)
        if not security.LookupPrivilegeValueW(None, "SeShutdownPrivilege", ctypes.byref(requested.luid)):
            raise ctypes.WinError(ctypes.get_last_error())

        previous = TokenPrivileges()
        returned_size = wintypes.DWORD()
        ctypes.set_last_error(0)
        adjusted = security.AdjustTokenPrivileges(
            token, False, ctypes.byref(requested), ctypes.sizeof(previous),
            ctypes.byref(previous), ctypes.byref(returned_size),
        )
        error = ctypes.get_last_error()
        if not adjusted or error:
            raise ctypes.WinError(error)
        try:
            yield
        finally:
            if previous.count and not security.AdjustTokenPrivileges(
                token, False, ctypes.byref(previous), 0, None, None
            ):
                raise ctypes.WinError(ctypes.get_last_error())
    finally:
        kernel.CloseHandle(token)


class WindowsPower:
    def __init__(self):
        self.api = ctypes.WinDLL("PowrProf", use_last_error=True)
        self.api.GetPwrCapabilities.argtypes = [ctypes.POINTER(PowerCapabilities)]
        self.api.GetPwrCapabilities.restype = ctypes.c_ubyte
        self.api.SetSuspendState.argtypes = [ctypes.c_ubyte, ctypes.c_ubyte, ctypes.c_ubyte]
        self.api.SetSuspendState.restype = ctypes.c_ubyte

    def supports_sleep(self):
        capabilities = PowerCapabilities()
        if not self.api.GetPwrCapabilities(ctypes.byref(capabilities)):
            raise ctypes.WinError(ctypes.get_last_error())
        return capabilities.supports_sleep()

    @contextmanager
    def prepare_sleep(self):
        def sleep():
            if not self.api.SetSuspendState(False, False, False):
                raise ctypes.WinError(ctypes.get_last_error())

        with shutdown_privilege():
            yield sleep

    def shutdown(self, *, restart):
        executable = Path(os.environ["SystemRoot"]) / "System32" / "shutdown.exe"
        subprocess.run(
            [str(executable), "/r" if restart else "/s", "/t", "0"],
            check=True,
            timeout=4,
            capture_output=True,
            creationflags=subprocess.CREATE_NO_WINDOW,
        )


class AgentServer(HTTPServer):
    allow_reuse_address = False

    def __init__(self, address, tls, nas_ip, secret, power):
        self.tls = tls
        self.allowed_peers = {nas_ip, "127.0.0.1"}
        self.authorization = f"Bearer {secret}".encode("ascii")
        self.power = power
        self.sleep_failed = False
        super().__init__(address, AgentHandler)

    def get_request(self):
        connection, peer = super().get_request()
        try:
            if peer[0] not in self.allowed_peers:
                raise PermissionError("Boti only accepts connections from TrueNAS and localhost.")
            connection.settimeout(4)
            return self.tls.wrap_socket(connection, server_side=True), peer
        except OSError:
            connection.close()
            raise


class AgentHandler(BaseHTTPRequestHandler):
    def log_message(self, format, *args):
        pass

    def reply(self, status, *, sleep_failed=False):
        self.send_response(status)
        self.send_header("Content-Length", "0")
        if sleep_failed:
            self.send_header(SLEEP_FAILED_HEADER, "1")
        self.end_headers()

    def is_authorized(self):
        authorization = self.headers.get("Authorization", "").encode("latin-1")
        if hmac.compare_digest(self.server.authorization, authorization):
            return True
        self.reply(403)
        return False

    def do_GET(self):
        if not self.is_authorized():
            return
        if self.path == "/status":
            self.reply(200, sleep_failed=self.server.sleep_failed)
        else:
            self.reply(404)

    def do_POST(self):
        if not self.is_authorized():
            return
        if self.path == "/sleep":
            self.handle_sleep()
            return
        if self.path not in ("/shutdown", "/restart"):
            self.reply(404)
            return
        try:
            self.server.power.shutdown(restart=self.path == "/restart")
        except subprocess.TimeoutExpired:
            LOGGER.warning("Brak potwierdzenia polecenia %s od Windows.", self.path)
            self.reply(504)
        except (OSError, subprocess.SubprocessError):
            LOGGER.warning("Windows odrzucił polecenie %s.", self.path)
            self.reply(503)
        else:
            LOGGER.info("Windows przyjął polecenie %s.", self.path)
            self.reply(202)

    def handle_sleep(self):
        acknowledged = False
        try:
            if not self.server.power.supports_sleep():
                LOGGER.info("Uśpienie jest niedostępne.")
                self.reply(409)
                return
            with self.server.power.prepare_sleep() as sleep:
                # The native call can block through the sleep/resume cycle.
                # Flush the response while Windows is still online.
                self.reply(202)
                acknowledged = True
                LOGGER.info("Wysłano polecenie uśpienia do Windows.")
                sleep()
        except OSError:
            LOGGER.warning("Próba uśpienia nie powiodła się.")
            if acknowledged:
                self.server.sleep_failed = True
            else:
                self.reply(503)
        else:
            self.server.sleep_failed = False


def check_local_agent(secret):
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    tls.load_verify_locations(cafile=str(ROOT / "agent.crt"))
    connection = http.client.HTTPSConnection("127.0.0.1", PORT, timeout=1, context=tls)
    try:
        connection.request("GET", "/status", headers={"Authorization": f"Bearer {secret}"})
        return connection.getresponse().status == 200
    finally:
        connection.close()


def main():
    parser = argparse.ArgumentParser(description="Pomocnik Boti dla Windows")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    settings = json.loads((ROOT / "agent.json").read_text(encoding="utf-8-sig"))
    nas_ip = str(ipaddress.IPv4Address(settings["nas_ip"]))
    secret = settings["secret"]
    if not re.fullmatch(r"[A-Za-z0-9_-]{43}", secret):
        raise ValueError("Invalid agent secret.")
    if args.check:
        try:
            return 0 if check_local_agent(secret) else 1
        except (OSError, http.client.HTTPException):
            return 1

    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(ROOT / "agent.crt", ROOT / "agent.key")
    with AgentServer(("0.0.0.0", PORT), tls, nas_ip, secret, WindowsPower()) as server:
        server.serve_forever()


if __name__ == "__main__":
    raise SystemExit(main())
