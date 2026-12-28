"""Exercise the real CloudSync app over loopback TLS with a throwaway account.

Run in server/cloud-sync's Python environment with httpx and cryptography installed.
Use --serve for native clients. Nothing is added to the OS trust store.
"""
import argparse
from base64 import b64encode
from datetime import datetime, timedelta, timezone
from io import BytesIO
import ipaddress
import json
import os
from pathlib import Path
import secrets
import socket
import ssl
import sys
import tempfile
import threading
import time

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.x509.oid import ExtendedKeyUsageOID, NameOID
import httpx
from PIL import Image
import uvicorn

ROOT = Path(__file__).resolve().parents[1]


def loopback_certificate(folder):
    now = datetime.now(timezone.utc)
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "Ink Canvas isolated test")])
    ca_key = ec.generate_private_key(ec.SECP256R1())
    key = ec.generate_private_key(ec.SECP256R1())

    def base(subject, public):
        return (x509.CertificateBuilder().subject_name(subject).issuer_name(name)
                .serial_number(x509.random_serial_number()).public_key(public)
                .add_extension(x509.SubjectKeyIdentifier.from_public_key(public), critical=False)
                .add_extension(x509.AuthorityKeyIdentifier.from_issuer_public_key(ca_key.public_key()), critical=False)
                .not_valid_before(now - timedelta(minutes=2)).not_valid_after(now + timedelta(hours=2)))

    ca = (base(name, ca_key.public_key()).add_extension(x509.BasicConstraints(True, 0), critical=True)
          .add_extension(x509.KeyUsage(False, False, False, False, False, True, True, None, None), critical=True)
          .sign(ca_key, hashes.SHA256()))
    subject = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "localhost")])
    cert = (base(subject, key.public_key()).add_extension(x509.BasicConstraints(False, None), critical=True)
            .add_extension(x509.SubjectAlternativeName([x509.DNSName("localhost"),
                           x509.IPAddress(ipaddress.ip_address("127.0.0.1"))]), critical=False)
            .add_extension(x509.ExtendedKeyUsage([ExtendedKeyUsageOID.SERVER_AUTH]), critical=False)
            .sign(ca_key, hashes.SHA256()))
    pem = serialization.Encoding.PEM
    (folder / "ca.pem").write_bytes(ca.public_bytes(pem))
    (folder / "localhost.pem").write_bytes(cert.public_bytes(pem))
    (folder / "localhost.key").write_bytes(key.private_bytes(
        pem, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))


def smoke(endpoint, path, credentials):
    spec = json.loads((ROOT / "shared/presentation/v1.json").read_text(encoding="utf-8"))
    with httpx.Client(base_url=endpoint, verify=ssl.create_default_context(cafile=str(path)),
                      timeout=8, trust_env=False) as client:
        def sign_in():
            result = client.post("/v1/auth/login", json=credentials).raise_for_status().json()
            return {"Authorization": "Bearer " + result["access_token"]}

        publisher, viewer = sign_in(), sign_in()
        picture = BytesIO()
        Image.new("RGB", (640, 360), (34, 90, 145)).save(picture, format="JPEG")
        for kind, sample in (("lab", spec["example"]), ("screen", b64encode(picture.getvalue()).decode("ascii"))):
            url = "/v1/presentations"
            body = {"kind": kind, "title": "Desktop and mobile"}
            created = client.post(url, json=body, headers=publisher).raise_for_status().json()
            assert created in client.get(url, headers=viewer).raise_for_status().json()["items"]
            route = url + "/" + created["id"]
            client.post(route + "/frame", headers=publisher, json={"seq": 1, "data": sample}).raise_for_status()
            frame = client.get(route + "/frame?after=0", headers=viewer).raise_for_status().json()
            assert frame == {"revision": 1, "data": sample}
            client.post(route + "/stop", headers=publisher, json={}).raise_for_status()
            assert client.get(route + "/frame", headers=viewer).status_code == 404
            print("PASS loopback HTTPS", kind, "publish, receive and stop", flush=True)


def run(folder, serve):
    loopback_certificate(folder)
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
        endpoint = f"https://127.0.0.1:{port}"
        os.environ.update(INKCLOUD_SIGNING_KEY=secrets.token_urlsafe(64), INKCLOUD_STORAGE="local",
                          INKCLOUD_DATABASE_URL=f"sqlite:///{folder / 'test.db'}",
                          INKCLOUD_OBJECT_DIRECTORY=str(folder / "objects"), INKCLOUD_PUBLIC_URL=endpoint)
        sys.path.insert(0, str(ROOT / "server/cloud-sync"))
        from app.main import app, passwords, Session, User

        config = uvicorn.Config(app, host="127.0.0.1", port=port, ssl_certfile=str(folder / "localhost.pem"),
                                ssl_keyfile=str(folder / "localhost.key"), access_log=False,
                                proxy_headers=False, log_level="warning")
        server = uvicorn.Server(config)
        thread = threading.Thread(target=server.run, kwargs={"sockets": [listener]}, daemon=True)
        thread.start()
        try:
            deadline = time.monotonic() + 15
            while not server.started:
                if not thread.is_alive() or time.monotonic() >= deadline:
                    raise RuntimeError("Test service failed to start")
                time.sleep(.05)
            credentials = {"email": "lab@example.invalid", "password": secrets.token_urlsafe(32)}
            with Session() as session:
                session.add(User(email=credentials["email"], password=passwords.hash(credentials["password"]),
                                 org="test"))
                session.commit()
            smoke(endpoint, folder / "ca.pem", credentials)
            if serve:
                account = folder / "connection.json"
                account.write_text(json.dumps({"serviceUrl": endpoint, "caFile": str(folder / "ca.pem"),
                                               **credentials}), encoding="utf-8")
                print("INKCANVAS_CLOUD_TEST_CONNECTION=" + str(account), flush=True)
                print("Create a file named stop next to connection.json to stop the local test service.", flush=True)
                deadline = time.monotonic() + 5400
                while thread.is_alive() and not (folder / "stop").exists() and time.monotonic() < deadline:
                    time.sleep(.35)
        finally:
            server.should_exit = True
            thread.join(10)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--serve", action="store_true")
    with tempfile.TemporaryDirectory(prefix="inkcanvas-lab-", ignore_cleanup_errors=True) as temp:
        run(Path(temp), parser.parse_args().serve)
