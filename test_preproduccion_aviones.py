"""Five pre-production quality gates for AeroArena3D (UNAJ, 2026-2).

The SDL canvas uses real keyboard/mouse input and RGB screenshots. An optional,
read-only state file from the running game confirms the specific action and
world boundary, avoiding false positives from scenery animation. The boundary
fixture changes only the initial aircraft location, not physics or assertions.
"""

from __future__ import annotations

import contextlib
import json
import math
import os
import platform
import shutil
import socket
import struct
import subprocess
import tempfile
import time
from pathlib import Path

import numpy as np
import psutil
import pytest
from PIL import ImageGrab

ROOT = Path(__file__).resolve().parent
WINDOWS = platform.system() == "Windows"
PORT = 27015
EVIDENCE = Path(
    os.environ.get("AEROARENA_EVIDENCE", ROOT / "entrega" / "evidencias")
).resolve()
EVIDENCE.mkdir(parents=True, exist_ok=True)


def record(name, value):
    (EVIDENCE / f"{name}.json").write_text(
        json.dumps(value, indent=2, ensure_ascii=False), encoding="utf-8"
    )


def wait_for(predicate, timeout=30, reason="Condition not reached"):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = predicate()
        if value:
            return value
        time.sleep(0.08)
    pytest.fail(reason)


@pytest.fixture(scope="session")
def exe_release_path():
    override = os.environ.get("AEROARENA_TEST_EXE")
    if override:
        exe = Path(override).resolve()
        assert exe.is_file(), f"Executable missing: {exe}"
        return exe
    basename = "AeroArena3D.exe" if WINDOWS else "AeroArena3D"
    candidates = [
        p
        for p in ROOT.rglob(basename)
        if p.is_file() and "obj" not in p.parts and "ref" not in p.parts
    ]
    preferred = [
        p
        for p in candidates
        if "dist" in p.parts or "Release" in p.parts or "Publish" in p.parts
    ]
    assert preferred or candidates, "No published executable was found"
    return max(preferred or candidates, key=lambda p: p.stat().st_mtime).resolve()


@pytest.fixture(scope="session")
def installer_path():
    override = os.environ.get("AEROARENA_INSTALLER")
    candidates = (
        [Path(override)] if override else list(ROOT.rglob("Instalar_AeroArena3D.exe"))
    )
    assert candidates and candidates[0].is_file(), "No installer available"
    return max(candidates, key=lambda p: p.stat().st_mtime).resolve()


class WindowInput:
    """Interact with the actual game window in Win32 or X11, not an input mock."""

    def __init__(self, pid, focus=True):
        if WINDOWS:
            from pywinauto import Desktop, keyboard, mouse

            self.keyboard, self.mouse = keyboard, mouse
            self.window = wait_for(
                lambda: self._win_find(Desktop, pid), 45, "Game window not found"
            )
            if focus:
                try:
                    self.window.set_focus()
                except Exception:
                    # RDP/Windows may reject SetForegroundWindow; a real click activates the game.
                    left, top, right, bottom = self.rect()
                    self.mouse.click(coords=((left + right) // 2, (top + bottom) // 2))
        else:
            from Xlib import XK, X, display
            from Xlib.ext import xtest
            from Xlib.protocol import event

            self.X, self.XK, self.xtest, self.event = X, XK, xtest, event
            self.display = display.Display()
            self.root = self.display.screen().root
            self.window = wait_for(
                lambda: self._x_find(self.root), 45, "Game window not found on X11"
            )
            self.window.set_input_focus(X.RevertToParent, X.CurrentTime)
            self.window.configure(stack_mode=X.Above)
            self.display.sync()

    @staticmethod
    def _win_find(desktop, pid):
        for window in desktop(backend="win32").windows(process=pid):
            if "AERO ARENA 3D" in window.window_text().upper() and window.is_visible():
                return window
        return None

    def _x_find(self, root):
        for child in root.query_tree().children:
            try:
                if (
                    "AERO ARENA 3D" in (child.get_wm_name() or "").upper()
                    and child.get_attributes().map_state == self.X.IsViewable
                ):
                    return child
                found = self._x_find(child)
                if found:
                    return found
            except Exception:
                continue
        return None

    def rect(self):
        if WINDOWS:
            import ctypes
            from ctypes import wintypes

            rect = wintypes.RECT()
            point = wintypes.POINT()
            ctypes.windll.user32.GetClientRect(self.window.handle, ctypes.byref(rect))
            ctypes.windll.user32.ClientToScreen(self.window.handle, ctypes.byref(point))
            return point.x, point.y, point.x + rect.right, point.y + rect.bottom
        geometry = self.window.get_geometry()
        translated = self.root.translate_coords(self.window, 0, 0)
        left, top = translated.x, translated.y
        return left, top, left + geometry.width, top + geometry.height

    def screenshot(self, name=None):
        image = ImageGrab.grab(bbox=self.rect()).convert("RGB")
        if name:
            image.save(EVIDENCE / f"{name}.png")
        return np.asarray(image)

    def _key(self, name, down):
        if WINDOWS:
            aliases = {
                "Up": "UP",
                "Down": "DOWN",
                "Left": "LEFT",
                "Right": "RIGHT",
                "Return": "ENTER",
                "Escape": "ESC",
                "space": "SPACE",
            }
            self.keyboard.send_keys(
                "{" + aliases.get(name, name.upper()) + (" down}" if down else " up}"),
                pause=0,
            )
        else:
            code = self.display.keysym_to_keycode(self.XK.string_to_keysym(name))
            self.xtest.fake_input(
                self.display, self.X.KeyPress if down else self.X.KeyRelease, code
            )
            self.display.sync()

    @contextlib.contextmanager
    def hold(self, key):
        self._key(key, True)
        try:
            yield
        finally:
            self._key(key, False)

    def tap(self, key):
        with self.hold(key):
            time.sleep(0.22)
        time.sleep(0.18)

    @contextlib.contextmanager
    def mouse_hold(self, x, y, width, height):
        left, top, right, bottom = self.rect()
        pos = (
            left + int(x * (right - left) / width),
            top + int(y * (bottom - top) / height),
        )
        if WINDOWS:
            self.mouse.move(coords=pos)
            self.mouse.press(button="left", coords=pos)
        else:
            self.xtest.fake_input(self.display, self.X.MotionNotify, x=pos[0], y=pos[1])
            self.display.sync()
            self.xtest.fake_input(self.display, self.X.ButtonPress, 1)
            self.display.sync()
        try:
            yield
        finally:
            if WINDOWS:
                self.mouse.release(button="left", coords=pos)
            else:
                self.xtest.fake_input(self.display, self.X.ButtonRelease, 1)
                self.display.sync()

    def close(self):
        if WINDOWS:
            self.window.post_message(0x0010, 0, 0)  # WM_CLOSE
        else:
            message = self.event.ClientMessage(
                window=self.window,
                client_type=self.display.intern_atom("WM_PROTOCOLS"),
                data=(
                    32,
                    [
                        self.display.intern_atom("WM_DELETE_WINDOW"),
                        self.X.CurrentTime,
                        0,
                        0,
                        0,
                    ],
                ),
            )
            self.window.send_event(message)
            self.display.sync()


class GameSession:
    def __init__(self, exe, folder, boundary=False, scenario=None):
        self.folder = folder
        self.folder.mkdir(parents=True, exist_ok=True)
        self.state_file = folder / "state.json"
        data = folder / "game-data"
        data.mkdir(exist_ok=True)
        (data / "settings.json").write_text(
            '{"FullScreen":false,"GraphicsQuality":0}', encoding="utf-8"
        )
        env = os.environ.copy()
        env.update(
            AEROARENA_QA_STATE=str(self.state_file), AEROARENA_DATA_DIR=str(data)
        )
        if boundary:
            env["AEROARENA_QA_SCENARIO"] = "boundary"
        elif scenario:
            env["AEROARENA_QA_SCENARIO"] = scenario
        if not WINDOWS:
            env.setdefault("SDL_VIDEODRIVER", "x11")
            env.setdefault("ALSOFT_DRIVERS", "null")
        self.log = (folder / "process.log").open("wb")
        self.process = subprocess.Popen(
            [str(exe)],
            cwd=exe.parent,
            env=env,
            stdout=self.log,
            stderr=subprocess.STDOUT,
        )
        self.window = None

    def state(self):
        assert self.process.poll() is None, (
            f"Game exited with code {self.process.returncode}; logs: {self.folder}"
        )
        try:
            return json.loads(self.state_file.read_text(encoding="utf-8"))
        except (FileNotFoundError, json.JSONDecodeError, PermissionError):
            return {}

    def await_state(self, predicate, timeout=45, reason="Game state not reached"):
        def read():
            state = self.state()
            return state if state and predicate(state) else None

        return wait_for(read, timeout, reason)

    def ready(self, focus=True):
        self.await_state(lambda s: s["ready"], 150, "Game did not finish loading")
        self.window = WindowInput(self.process.pid, focus=focus)
        return self.state()

    def main_menu(self):
        self.ready()
        if self.state()["screen"] == "Intro":
            time.sleep(2.0)  # Intro accepts input only after its initial animation.
            for _ in range(4):
                if self.state()["screen"] != "Intro":
                    break
                with self.window.hold("Return"):
                    time.sleep(0.65)
                time.sleep(1.3)
        return self.await_state(
            lambda s: s["screen"] == "Main", 30, "Main menu did not open"
        )

    @contextlib.contextmanager
    def button(self, name):
        state = self.state()
        area = state["buttons"][name]
        with self.window.mouse_hold(
            area["x"] + area["width"] / 2,
            area["y"] + area["height"] / 2,
            state["width"],
            state["height"],
        ):
            yield

    def click(self, name):
        with self.button(name):
            time.sleep(0.35)
        time.sleep(0.2)

    def start_arena(self):
        state = self.main_menu()
        if state["mode"] != "SoloArena":
            self.click("Mode")
            self.await_state(lambda s: s["mode"] == "SoloArena")
        self.click("Start")
        return self.await_state(
            lambda s: s["screen"] == "Playing" and s["player"]["Alive"]
        )

    def host(self):
        self.main_menu()
        self.click("Online")
        self.await_state(lambda s: s["screen"] == "OnlineLobby")
        state = self.state()
        # Row 1 is CREAR SALA PVP. This is a drawn SDL control, not a UIA child.
        x = state["width"] / 2
        y = (state["height"] - 500) / 2 + 114 + 54 + 23
        with self.window.mouse_hold(x, y, state["width"], state["height"]):
            time.sleep(0.35)
        return self.await_state(
            lambda s: s["screen"] == "Playing" and s["network"]["role"] == "Host",
            30,
            "Host not started",
        )

    def close(self, strict=False):
        try:
            if self.process.poll() is None:
                if self.window is None:
                    try:
                        self.window = WindowInput(self.process.pid)
                    except Exception:
                        pass
                if self.window is not None:
                    self.window.close()
                    try:
                        self.process.wait(timeout=10)
                    except subprocess.TimeoutExpired:
                        pass
                if self.process.poll() is None:
                    self.process.kill()
                    self.process.wait(timeout=5)
                    if strict:
                        pytest.fail("Game did not close normally")
            if strict:
                assert self.process.returncode == 0, (
                    f"Game exit code {self.process.returncode}"
                )
                assert not (self.folder / "game-data" / "crash.log").exists(), (
                    "Game wrote a crash log"
                )
        finally:
            self.log.close()


def session(exe, tmp_path, name, boundary=False):
    return GameSession(exe, tmp_path / name, boundary)


def diff(before, after):
    assert before.shape == after.shape, "Window size changed during visual check"
    return float(
        np.count_nonzero(
            np.sum(np.abs(before.astype(np.int16) - after.astype(np.int16)), axis=2)
            > 20
        )
        / before.shape[0]
        / before.shape[1]
        * 100
    )


def test_01_estabilidad_ciclo_vida_y_recursos(exe_release_path, tmp_path):
    game = session(exe_release_path, tmp_path, "TC01")
    try:
        started = time.monotonic()
        time.sleep(3)
        assert game.process.poll() is None, "Failed immediately"
        info = psutil.Process(game.process.pid)
        initial = info.memory_info().rss / 1024**2
        time.sleep(max(0, 50 - (time.monotonic() - started)))
        assert game.process.poll() is None, "Game exited before 50 seconds"
        final = info.memory_info().rss / 1024**2
        record(
            "TC01",
            {
                "seconds": 50,
                "initial_mib": initial,
                "final_mib": final,
                "increase_mib": final - initial,
                "limit_mib": 250,
            },
        )
        assert final - initial < 250, f"Memory increased {final - initial:.2f} MiB"
        print(
            f"50 s; RSS {initial:.2f} -> {final:.2f} MiB; delta {final - initial:.2f} MiB"
        )
        game.ready(focus=False)
        game.window.screenshot("TC01_estabilidad")
        game.close(strict=True)
    finally:
        if not game.log.closed:
            game.close()


def test_02_controles_vuelo_disparo_y_limites(exe_release_path, tmp_path):
    game = session(exe_release_path, tmp_path, "TC02", boundary=True)
    metrics = []
    try:
        game.start_arena()
        game.await_state(
            lambda s: s["player"]["boundaryHits"] > 0,
            30,
            "Aircraft did not reach actual world boundary",
        )
        game.window.screenshot("TC02_limite")
        controls = [
            ("Forward", "Up", "Airspeed", 1),
            ("Brake", "Down", "Airspeed", -1),
            ("Left", "Left", "Roll", 1),
            ("Right", "Right", "Roll", -1),
            ("Fire", "space", "shots", 1),
        ]
        for channel in ("keyboard", "screen"):
            if channel == "screen":
                game.window.tap("F3")
                game.await_state(lambda s: s["pointerMode"])
            for name, key, field, direction in controls:
                baseline = game.state()["player"][field]
                before = game.window.screenshot()
                with (
                    game.window.hold(key)
                    if channel == "keyboard"
                    else game.button(name)
                ):

                    def changed(s, field=field, baseline=baseline, direction=direction):
                        change = s["player"][field] - baseline
                        if field == "Roll":
                            change = math.atan2(math.sin(change), math.cos(change))
                        return direction * change > (0.03 if field == "Roll" else 0.1)

                    after = game.await_state(
                        changed, 12, f"No response {channel} {name}"
                    )

                    # A software renderer may publish state before its new frame reaches the screen.
                    def changed_frame(before=before):
                        current = game.window.screenshot()
                        return diff(before, current) > 0.05

                    wait_for(
                        changed_frame,
                        12,
                        f"No visible frame response for {channel} {name}",
                    )
                    current = game.window.screenshot(f"TC02_{channel}_{name}")
                pixels = diff(before, current)
                assert pixels > 0.05, (
                    f"No visible response for {channel} {name}: {pixels:.4f}%"
                )
                metrics.append(
                    {
                        "input": channel,
                        "control": name,
                        "before": baseline,
                        "after": after["player"][field],
                        "visual_percent": pixels,
                    }
                )
                time.sleep(0.2)
        state = game.state()
        position = state["player"]["position"]
        limits = state["limits"]
        assert (
            abs(position["x"]) <= limits["horizontal"]
            and abs(position["z"]) <= limits["horizontal"]
        )
        assert limits["minAltitude"] <= position["y"] <= limits["maxAltitude"]
        record(
            "TC02",
            {
                "actions": metrics,
                "boundary_hits": state["player"]["boundaryHits"],
                "position": position,
                "limits": limits,
            },
        )
    finally:
        game.close()


class UdpPilot:
    """Independent UDP test client using the real game's documented binary protocol."""

    def __init__(self, index):
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.bind(("127.0.0.1", 0))
        self.socket.setblocking(False)
        self.name = f"QA{index}".encode()
        self.slot = None
        self.room = None

    def send(self, data):
        self.socket.sendto(data, ("127.0.0.1", PORT))

    def join(self):
        self.send(bytes([1, 0, len(self.name)]) + self.name)

    def state(self):
        if self.slot is not None:
            self.send(
                struct.pack(
                    "<BBB9fh??hi",
                    3,
                    self.slot,
                    0,
                    100.0 * self.slot,
                    250.0,
                    150.0,
                    1.0,
                    0.0,
                    0.0,
                    0.0,
                    0.0,
                    0.0,
                    100,
                    True,
                    False,
                    0,
                    0,
                )
                + bytes([len(self.name)])
                + self.name
            )

    def poll(self):
        while True:
            try:
                packet, _ = self.socket.recvfrom(4096)
            except BlockingIOError:
                return
            if packet[0] == 2:
                self.slot = packet[1]
            elif packet[0] == 10:
                seq, humans, bots = struct.unpack_from("<IBB", packet, 1)
                snapshots = [
                    struct.unpack_from("<B9fii?", packet, 7 + i * 46)
                    for i in range(bots)
                ]
                self.room = {
                    "sequence": seq,
                    "humans": humans,
                    "bots": bots,
                    "positions": [list(s[1:4]) for s in snapshots],
                }

    def close(self):
        if self.slot is not None:
            self.send(bytes([9, self.slot]))
        self.socket.close()


def test_03_red_y_activacion_automatica_bots(exe_release_path, tmp_path):
    game = GameSession(exe_release_path, tmp_path / "TC03", scenario="network")
    clients = []
    rows = []
    try:
        initial = game.host()
        assert initial["network"]["humans"] == 1 and initial["network"]["botCount"] == 5
        assert any(
            c.laddr.port == PORT and c.pid == game.process.pid
            for c in psutil.net_connections(kind="udp")
        ), "UDP host is not listening"
        start_positions = [b["position"] for b in initial["network"]["bots"]]
        frame = game.window.screenshot("TC03_host_5_bots")
        time.sleep(3)
        later = game.state()
        assert [b["position"] for b in later["network"]["bots"]] != start_positions, (
            "Bots did not move autonomously"
        )
        changed = diff(frame, game.window.screenshot("TC03_bots_movimiento"))
        assert changed > 0.20
        fired = game.await_state(
            lambda s: s["network"]["botShots"] > 0, 120, "No autonomous bot fired"
        )
        game.window.screenshot("TC03_bots_disparo")
        for index in range(1, 6):
            pilot = UdpPilot(index)
            clients.append(pilot)
            pilot.join()
            wait_for(
                lambda pilot=pilot: pilot.poll() or pilot.slot,
                15,
                "Client was not accepted",
            )
            for connected in clients:
                connected.state()

            def room_synced(index=index):
                for connected in clients:
                    connected.poll()
                    connected.state()
                s = game.state().get("network")
                if s is None:
                    return None
                return (
                    s
                    if s["humans"] == index + 1
                    and s["botCount"] == 5 - index
                    and all(
                        c.room
                        and c.room["humans"] == index + 1
                        and c.room["bots"] == 5 - index
                        for c in clients
                    )
                    else None
                )

            result = wait_for(
                room_synced, 15, "Human or bot counts differ between host and clients"
            )
            rows.append(
                {
                    "humans": result["humans"],
                    "bots": result["botCount"],
                    "clients_reported": pilot.room["humans"],
                }
            )
        game.window.screenshot("TC03_sala_llena")
        clients.pop().close()
        for client in clients:
            client.state()
        game.await_state(
            lambda state: (
                state["network"]["humans"] == 5
                and state["network"]["botCount"] == 1
            ),
            15,
            "Bot not restored after disconnect",
        )
        for client in clients:
            client.close()
        clients.clear()
        game.await_state(
            lambda s: s["network"]["humans"] == 1 and s["network"]["botCount"] == 5, 20
        )
        record(
            "TC03",
            {
                "port": PORT,
                "autonomous_visual_percent": changed,
                "bot_shots": fired["network"]["botShots"],
                "sala": rows,
                "bots_after_disconnect": 5,
            },
        )
        game.close(strict=True)
        assert not any(
            c.laddr.port == PORT and c.pid == game.process.pid
            for c in psutil.net_connections(kind="udp")
        )
    finally:
        for client in clients:
            client.close()
        if not game.log.closed:
            game.close()


def test_04_certificado_digital_instalador(installer_path, exe_release_path):
    cert = installer_path.parent / "CertificadoAeroArena3D.cer"
    assert cert.is_file(), "Public signing certificate missing"
    win_exe = installer_path.parent / "win-x64" / "AeroArena3D.exe"
    assert win_exe.is_file(), "Windows executable missing from release"
    results = []
    for artifact in (win_exe, installer_path):
        if WINDOWS:
            escaped = str(artifact).replace("'", "''")
            command = f"$s=Get-AuthenticodeSignature -LiteralPath '{escaped}'; [pscustomobject]@{{Status=$s.Status.ToString();Subject=$s.SignerCertificate.Subject;Thumbprint=$s.SignerCertificate.Thumbprint;Timestamp=($null -ne $s.TimeStamperCertificate)}} | ConvertTo-Json -Compress"
            output = subprocess.run(
                ["powershell", "-NoProfile", "-Command", command],
                capture_output=True,
                text=True,
                check=True,
            )
            data = json.loads(output.stdout)
            assert data["Status"] == "Valid", (
                f"Invalid signature {artifact.name}: {data}"
            )
            assert data["Timestamp"], "Timestamp missing"
        else:
            tool = os.environ.get("OSSLSIGNCODE", "osslsigncode")
            with tempfile.TemporaryDirectory() as folder:
                pem = Path(folder) / "cert.pem"
                subprocess.run(
                    [
                        "openssl",
                        "x509",
                        "-inform",
                        "DER",
                        "-in",
                        str(cert),
                        "-out",
                        str(pem),
                    ],
                    check=True,
                )
                output = subprocess.run(
                    [tool, "verify", "-CAfile", str(pem), "-in", str(artifact)],
                    capture_output=True,
                    text=True,
                )
            assert output.returncode == 0, output.stdout + output.stderr
            assert "Timestamp" in output.stdout and "Succeeded" in output.stdout, (
                "Timestamp or verified signature missing"
            )
            data = {
                "Status": "Valid against academic certificate (osslsigncode)",
                "verification": output.stdout,
            }
        results.append({"file": artifact.name, **data})
    record("TC04", results)


def test_05_portabilidad_entorno_usuario_final(
    exe_release_path, installer_path, tmp_path
):
    source = installer_path.parent / "win-x64" if WINDOWS else exe_release_path.parent
    assert not list(source.rglob("*.cs")) and not list(source.rglob("*.csproj"))
    assert len(list(source.glob("*.dll"))) > 0
    isolated = tmp_path / "AppCliente"
    shutil.copytree(source, isolated)
    if WINDOWS:
        assert all(
            (isolated / f).is_file()
            for f in ("coreclr.dll", "hostfxr.dll", "SDL2.dll", "openal.dll")
        ), "Missing runtime or native libraries"
    old_path = os.environ.get("PATH", "")
    old_root = os.environ.get("DOTNET_ROOT")
    try:
        if WINDOWS:
            os.environ["PATH"] = str(Path(os.environ["SystemRoot"]) / "System32")
            os.environ["DOTNET_ROOT"] = str(tmp_path / "no-runtime")
        game = session(isolated / exe_release_path.name, tmp_path, "TC05")
        try:
            time.sleep(8)
            assert game.process.poll() is None, "Isolated executable failed to launch"
            game.ready(focus=False)
            game.window.screenshot("TC05_ejecucion_aislada")
            game.close(strict=True)
        finally:
            if not game.log.closed:
                game.close()
        result = {
            "platform": platform.platform(),
            "isolated_launch": True,
            "sdk_required": False if WINDOWS else "Linux runtime test",
            "installer_test": "Only Windows",
        }
        if WINDOWS:
            install_path = tmp_path / "Instalado"
            subprocess.run(
                [str(installer_path), "/S", f"/D={install_path}"],
                check=True,
                timeout=180,
            )
            assert (install_path / "AeroArena3D.exe").exists()
            installed = session(
                install_path / "AeroArena3D.exe", tmp_path, "TC05-installed"
            )
            try:
                installed.ready(focus=False)
                installed.window.screenshot("TC05_instalado")
                installed.close(strict=True)
            finally:
                if not installed.log.closed:
                    installed.close()
            subprocess.run(
                [str(install_path / "Uninstall.exe"), "/S"], check=True, timeout=180
            )
            wait_for(
                lambda: not (install_path / "AeroArena3D.exe").exists(),
                30,
                "Uninstaller left executable",
            )
            result["installer_test"] = "Installation, launch and uninstall passed"
        record("TC05", result)
    finally:
        os.environ["PATH"] = old_path
        if old_root is None:
            os.environ.pop("DOTNET_ROOT", None)
        else:
            os.environ["DOTNET_ROOT"] = old_root
