#!/usr/bin/env python3
"""Valida dos clientes gráficos en Linux usando Xvfb y el servidor dedicado."""
from __future__ import annotations

import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from test_preproduccion_aviones import GameSession, wait_for
from PIL import ImageGrab


def stop_process(process, *, abrupt=False):
    if process.poll() is None:
        if abrupt:
            process.kill()
        else:
            process.terminate()
        try:
            process.wait(timeout=15)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=5)
    return process.returncode


def wait_for_display(name):
    result = subprocess.run(
        ["xdpyinfo", "-display", name], stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL, check=False,
    )
    return result.returncode == 0


def health_available(port):
    try:
        with urlopen(f"http://127.0.0.1:{port}", timeout=1) as response:
            return response.status == 200 and response.read() == b"ok\n"
    except OSError:
        return False


def screenshot(client, display_name, path):
    ImageGrab.grab(bbox=client.window.rect(), xdisplay=display_name).convert("RGB").save(path)


def join_room(client, display_name, hostname):
    os.environ["DISPLAY"] = display_name
    client.main_menu()
    client.click("Online")
    client.await_state(lambda state: state["screen"] == "OnlineLobby")
    client.click("ServerAddress")
    for _ in client.state()["network"]["host"]:
        client.window.tap("BackSpace")
    for character in hostname:
        client.window.tap(character)
    client.window.tap("Return")
    client.await_state(lambda state: state["network"]["host"] == hostname,
                       reason="El campo DNS no conservó el hostname ingresado")
    client.click("JoinServer")


def connected(client, expected_humans, expected_bots, port):
    def check(state):
        network = state["network"]
        return (
            state["screen"] == "Playing" and network["Connected"] and
            network["dedicated"] and network["role"] == "Client" and
            network["port"] == port and network["host"] == "localhost" and
            network["humans"] == expected_humans and network["botCount"] == expected_bots and
            network["remoteCount"] == expected_humans - 1 and
            network["localSlot"] > 0
        )
    return client.await_state(check, timeout=90, reason="No se alcanzó el estado esperado de sala dedicada")


def both_connected(clients, port):
    states = [connected(client, 2, 4, port) for client in clients]
    first, second = [state["network"] for state in states]
    assert first["localSlot"] != second["localSlot"]
    assert first["remoteSlots"] == [second["localSlot"]]
    assert second["remoteSlots"] == [first["localSlot"]]
    return [state["network"] for state in states]


def disconnected(client):
    return client.await_state(
        lambda state: (
            state["screen"] == "OnlineLobby" and
            not state["network"]["Connected"] and
            state["network"]["role"] == "Client" and
            state["network"]["localSlot"] == -1 and
            state["network"]["reconnecting"] and
            state["network"]["remoteCount"] == 0 and
            state["network"]["botCount"] == 0
        ),
        timeout=90, reason="El cliente no detectó la caída del servidor",
    )["network"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--client", type=Path, default=ROOT / "bin/Release/net8.0/AeroArena3D")
    parser.add_argument("--server", type=Path, default=ROOT / "Server/bin/Release/net8.0/AeroArena3D.Server")
    parser.add_argument("--evidence", type=Path, default=ROOT / "entrega/evidencias/servidor-grafico")
    parser.add_argument("--port", type=int, default=27315)
    parser.add_argument("--health-port", type=int, default=27316)
    parser.add_argument("--displays", nargs=2, default=[":101", ":102"])
    args = parser.parse_args()
    client_exe, server_exe = args.client.resolve(), args.server.resolve()
    evidence = args.evidence.resolve()
    evidence.mkdir(parents=True, exist_ok=True)
    assert client_exe.is_file() and server_exe.is_file()
    assert not health_available(args.health_port), "Puerto TCP de salud ya ocupado"
    assert not any(wait_for_display(name) for name in args.displays), "Pantalla X11 ocupada"

    environment = {
        "AEROARENA_PORT": str(args.port), "AEROARENA_HEALTH_PORT": str(args.health_port),
        "AEROARENA_MIN_PLAYERS": "6", "AEROARENA_MAX_PLAYERS": "6",
        "AEROARENA_PEER_TIMEOUT": "3", "SDL_VIDEODRIVER": "x11",
        "ALSOFT_DRIVERS": "null", "LIBGL_ALWAYS_SOFTWARE": "1", "LP_NUM_THREADS": "2",
    }
    os.environ.update(environment)
    result = {
        "udp_port": args.port, "tcp_health_port": args.health_port,
        "hostname": "localhost", "client": str(client_exe.relative_to(ROOT)) if client_exe.is_relative_to(ROOT) else str(client_exe),
        "server": str(server_exe.relative_to(ROOT)) if server_exe.is_relative_to(ROOT) else str(server_exe),
        "shared_client_sha256": hashlib.sha256((client_exe.parent / "AeroArena3D.Shared.dll").read_bytes()).hexdigest(),
        "shared_server_sha256": hashlib.sha256((server_exe.parent / "AeroArena3D.Shared.dll").read_bytes()).hexdigest(),
        "started_at_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "passed": False,
    }

    def start_server(stack, label):
        logfile = stack.enter_context((evidence / f"{label}.log").open("wb"))
        process = subprocess.Popen([str(server_exe)], env=os.environ.copy(),
                                   cwd=server_exe.parent, stdout=logfile, stderr=subprocess.STDOUT)
        stack.callback(stop_process, process)
        wait_for(lambda: health_available(args.health_port), timeout=15,
                 reason="El servidor no abrió el puerto de salud")
        return process

    try:
        with ExitStack() as stack:
            for display_name in args.displays:
                process = subprocess.Popen(
                    ["Xvfb", display_name, "-screen", "0", "1280x800x24", "-nolisten", "tcp"],
                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                )
                stack.callback(stop_process, process)
                wait_for(lambda: wait_for_display(display_name), timeout=10,
                         reason="No se inició Xvfb")
            server = start_server(stack, "servidor-inicial")
            result["health_initial"] = True
            clients = []

            for index, display_name in enumerate(args.displays):
                os.environ["DISPLAY"] = display_name
                game_folder = evidence / f"cliente-{index + 1}"
                state_file = game_folder / "state.json"
                if state_file.exists():
                    state_file.unlink()
                client = GameSession(client_exe, game_folder)
                clients.append(client)
                stack.callback(client.close)
                join_room(client, display_name, "localhost")
                if index == 0:
                    result["one_human"] = connected(client, 1, 5, args.port)["network"]
                    result["bot_shots_seen"] = client.await_state(
                        lambda state: state["network"]["botShots"] > 0,
                        timeout=30, reason="El cliente no recibió disparos de bots del servidor",
                    )["network"]["botShots"]
                    screenshot(client, display_name, evidence / "01-un-humano-cinco-bots.png")
                    print("Un cliente gráfico: 1 humano, 5 bots.", flush=True)

            result["two_humans"] = both_connected(clients, args.port)
            for index, client in enumerate(clients):
                screenshot(client, args.displays[index], evidence / f"02-cliente-{index + 1}-dos-humanos-cuatro-bots.png")
            print("Dos clientes gráficos: 2 humanos, 4 bots y pilotos remotos mutuos.", flush=True)

            # La muerte abrupta garantiza que no llega un paquete Disconnect.
            result["abrupt_exit_code"] = stop_process(server, abrupt=True)
            result["during_outage"] = [disconnected(client) for client in clients]
            for index, client in enumerate(clients):
                screenshot(client, args.displays[index], evidence / f"03-cliente-{index + 1}-reconectando.png")
            assert not health_available(args.health_port)
            print("Caída detectada sin señal de cierre. Ambos esperan reconexión.", flush=True)

            server = start_server(stack, "servidor-reiniciado")
            result["after_reconnect"] = both_connected(clients, args.port)
            for index, client in enumerate(clients):
                screenshot(client, args.displays[index], evidence / f"04-cliente-{index + 1}-reconectado.png")
            print("Reinicio: ambos clientes se reconectaron sin interacción adicional.", flush=True)
            result["graceful_exit_code"] = stop_process(server)
            assert result["graceful_exit_code"] == 0
            assert not health_available(args.health_port)
            result["passed"] = True
    finally:
        (evidence / "integracion.json").write_text(
            json.dumps(result, indent=2, ensure_ascii=False), encoding="utf-8"
        )


if __name__ == "__main__":
    main()
