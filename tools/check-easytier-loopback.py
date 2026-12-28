"""Run three verified, temporary EasyTier peers on loopback without TUN or Internet.

Run prepare-easytier.ps1 -ForTests before using this check. RPC data comes from
these three synthetic instances only. No system EasyTier instance is queried.
"""
from contextlib import ExitStack
from hashlib import sha256
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
PIN = json.loads((ROOT / "shared/plugins/easytier-win-x64.json").read_text(encoding="utf-8"))
BINS = ROOT / "artifacts" / ("qa-easytier-" + PIN["version"].replace(".", ""))
LOOP = "127.0.0.1"


def stop(process):
    if process.poll() is None:
        process.terminate()
    try:
        process.wait(timeout=4)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=4)


def test_network():
    ports = []
    # Reserve distinct loopback endpoints until immediately before test startup.
    with ExitStack() as sockets:
        for _ in range(4):
            server = sockets.enter_context(socket.socket())
            server.bind((LOOP, 0))
            ports.append(server.getsockname()[1])
    with tempfile.TemporaryDirectory(prefix="inkcanvas-et-") as work, ExitStack() as stack:
        for name, digest in PIN["files"].items():
            if Path(name).name != name or name not in {"easytier-core.exe", "easytier-cli.exe", "Packet.dll", "wintun.dll"}:
                raise ValueError("Unknown EasyTier component")
            data = (BINS / name).read_bytes()
            if sha256(data).hexdigest() != digest:
                raise ValueError("Untrusted EasyTier component")
            (Path(work) / name).write_bytes(data)
        clean = {k: os.environ[k] for k in ("SystemRoot", "WINDIR") if k in os.environ}
        clean.update({"TEMP": work, "TMP": work, "PATH": str(Path(os.environ["SystemRoot"]) / "System32")})
        core = str(Path(work) / "easytier-core.exe")
        cli = str(Path(work) / "easytier-cli.exe")
        private = dict(clean, ET_NETWORK_SECRET=secrets.token_urlsafe(32))
        network = "inkcanvas-lab-" + secrets.token_hex(8)
        instances = []
        for offset in range(3):
            host = ("board", "tablet", "phone")[offset]
            args = [core, "--instance-name", host, "--hostname", host, "--network-name", network,
                    "--machine-id", str(uuid.uuid4()), "--ipv4", f"10.164.211.{offset + 1}/24",
                    "--rpc-portal", f"{LOOP}:{ports[offset]}", "--rpc-portal-whitelist", f"{LOOP}/32",
                    "--stun-servers", "--tcp-stun-servers", "--stun-servers-v6", "--no-tun",
                    "--bind-device=false", "--private-mode", "--secure-mode", "--disable-p2p", "--disable-upnp", "--disable-ipv6",
                    "--disable-tcp-hole-punching", "--disable-udp-hole-punching",
                    "--console-log-level", "error"]
            endpoint = f"tcp://{LOOP}:{ports[3]}"
            args += ["--listeners", endpoint] if offset == 0 else ["--no-listener", "--peers", endpoint]
            proc = subprocess.Popen(args, cwd=work, env=private, creationflags=subprocess.CREATE_NO_WINDOW,
                                    stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
            stack.callback(stop, proc)
            instances.append(proc)
        deadline = time.monotonic() + 14
        confirmed = set()
        last = {}
        while time.monotonic() < deadline:
            if any(p.poll() is not None for p in instances):
                raise RuntimeError("An isolated EasyTier process failed. Check that loopback is available.")
            for idx in range(3):
                if idx in confirmed:
                    continue
                result = subprocess.run([cli, "--rpc-portal", f"{LOOP}:{ports[idx]}", "--output", "json", "peer"],
                                        cwd=work, env=clean, capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW,
                                        timeout=4, stdin=subprocess.DEVNULL)
                last[idx] = (result.returncode, len(result.stdout))
                if result.returncode or len(result.stdout) > 1024 * 1024:
                    continue
                peers = json.loads(result.stdout)
                last[idx] = (len(peers), [tuple(sorted(row.keys())) for row in peers[:2]] if isinstance(peers, list) else "not a list")
                if not isinstance(peers, list) or len(peers) != 3:
                    continue
                if {p.get("hostname") for p in peers} != {"board", "tablet", "phone"}:
                    raise RuntimeError("Unexpected peer name in local-only fixture")
                allowed = ("cidr", "ipv4", "hostname", "cost")
                filtered = [{k: p[k] for k in allowed if k in p} for p in peers]
                if {p.get("ipv4") for p in peers} != {"10.164.211.1", "10.164.211.2", "10.164.211.3"}:
                    raise RuntimeError("Unexpected virtual endpoints")
                if sorted(p.get("cost") for p in peers) != sorted(["Local", "p2p", "p2p" if idx == 0 else "relay(2)"]):
                    continue
                print(json.dumps(filtered), flush=True)
                confirmed.add(idx)
            if len(confirmed) == 3:
                break
            time.sleep(0.25)
        if len(confirmed) != 3:
            raise TimeoutError("All isolated EasyTier instances must report their peer. " + str(last))
        subprocess.run(["dotnet", "run", "--file", "tools/EasyTierPeerProbe.cs", "-c", "Release", "--", work,
                        str(ports[0]), str(ports[1]), str(ports[2])], cwd=ROOT, timeout=90, check=True)
        print("PASS all three EasyTier peer lists on loopback, no TUN")


if __name__ == "__main__":
    test_network()
