import base64
from copy import deepcopy
from io import BytesIO
import json
from pathlib import Path
import uuid

from fastapi.testclient import TestClient
from PIL import Image
import pytest

from app.main import app, presentations, passwords, User, Session

SPEC = json.loads((Path(__file__).resolve().parents[3] / "shared/presentation/v1.json").read_text("utf-8"))
LAB = SPEC["example"]
URL = "/v1/presentations"


def account(client):
    auth = {"email": uuid.uuid4().hex + "@example.invalid", "password": "test-teacher-2026"}
    with Session() as session:
        session.add(User(email=auth["email"], password=passwords.hash(auth["password"]), org="physics"))
        session.commit()
    def sign_in():
        response = client.post("/v1/auth/login", json=auth)
        assert response.status_code == 200
        return {"Authorization": "Bearer " + response.json()["access_token"]}
    return sign_in


def image(size=(24, 32), kind="JPEG"):
    content = BytesIO()
    Image.new("RGB", size, "blue").save(content, format=kind)
    return base64.b64encode(content.getvalue()).decode()


@pytest.fixture
def connection(monkeypatch):
    now = [0.0]
    monkeypatch.setattr(presentations, "clock", lambda: now[0])
    with TestClient(app, base_url="https://testserver") as client:
        login = account(client)
        yield client, login(), now, login
    assert not presentations.views


def begin(client, headers, kind="lab"):
    response = client.post(URL, headers=headers, json={"kind": kind, "title": "课堂实验"})
    assert response.status_code == 200, response.text
    item = response.json()
    assert item == {"kind": kind, "title": "课堂实验", "revision": 0, "id": item["id"]}
    assert len(item["id"]) == 32
    return URL + "/" + item["id"]


@pytest.mark.parametrize("kind", ["screen", "lab"])
def test_publish_watch_from_second_device_and_stop(connection, kind):
    client, headers, now, sign_in = connection
    viewer = sign_in()
    other = account(client)()
    assert client.get(URL).status_code == 401
    route = begin(client, headers, kind)
    assert client.get(URL, headers=other).json() == {"items": []}
    assert client.get(URL, headers=viewer).json()["items"][0]["kind"] == kind
    assert client.get(route + "/frame", headers=viewer).json() == {"revision": 0, "data": None}
    frame = image() if kind == "screen" else LAB
    body = {"seq": 1, "data": frame}
    assert client.post(route + "/frame", headers=other, json=body).status_code == 404
    assert client.post(route + "/frame", headers=headers, json=body).json() == {"revision": 1}
    watched = client.get(route + "/frame?after=0", headers=viewer)
    assert watched.headers["cache-control"] == "no-store"
    assert watched.json() == {"revision": 1, "data": frame}
    assert client.get(route + "/frame", headers=other).status_code == 404
    assert client.get(route + "/frame?after=1", headers=viewer).json() == {"revision": 1, "data": None}
    assert client.post(route + "/frame", headers=headers, json=body).status_code == 409
    latest = image((44, 20)) if kind == "screen" else {**LAB, "seq": 4, "running": False}
    assert client.post(route + "/frame", headers=headers, json={"seq": 4, "data": latest}).json() == {"revision": 4}
    assert client.get(route + "/frame?after=1", headers=viewer).json() == {"revision": 4, "data": latest}
    assert client.post(route + "/stop", headers=other, json={}).status_code == 404
    assert client.post(route + "/stop", headers=headers, json={}).json() == {"stopped": True}
    assert client.get(route + "/frame", headers=viewer).status_code == 404
    assert client.post(route + "/frame", headers=headers, json=body).status_code == 404
    assert not presentations.views


def test_invalid_lab_frames_never_replace_the_chart(connection):
    client, headers, now, _ = connection
    url = begin(client, headers) + "/frame"
    def submit(data, seq=1):
        now[0] += 1
        return client.post(url, headers=headers, json={"seq": seq, "data": data}).status_code
    assert submit(LAB) == 200
    for change in [{"seq": 3}, {"seq": 2.0}, {"v": True}, {"title": " \t"}, {"xUnit": "m" * 17},
                   {"title": "标题\u202Etxt"}, {"xName": ""}, {"running": 1}, {"x": [0] * 257},
                   {"x": [0, 1, True, 3]}, {"x": [0, 1, 1e13, 3]}, {"channels": []},
                   {"channels": [LAB["channels"][0]] * 7}, {"raw": "not a chart"}]:
        assert submit({**LAB, "seq": 2, **change}, 2) == 422
    altered = deepcopy(LAB)
    altered["channels"][0]["values"].pop()
    assert submit({**altered, "seq": 2}, 2) == 422
    assert submit(image(), 2) == 422
    assert submit(LAB, True) == 422
    assert submit(LAB, 2**31) == 422
    now[0] += 1
    assert client.post(url, headers={**headers, "Content-Type": "application/json"},
                       content=b'{"seq":2,"seq":2,"data":{}}').status_code == 422
    assert client.post(url, headers=headers, json={"seq": 2, "data": "a" * 67000}).status_code == 413
    assert client.get(url, headers=headers).json() == {"revision": 1, "data": LAB}


def test_invalid_screen_frames_and_headers(connection):
    client, headers, now, _ = connection
    url = begin(client, headers, "screen") + "/frame"
    for data, status in [(image(kind="PNG"), 422), (image((4097, 1)), 413), (image((3200, 2800)), 413),
                         ("", 422), ("invalid", 422), ("/9j/AA==", 422), (LAB, 422), ("A" * 701000, 413)]:
        now[0] += 1
        assert client.post(url, headers=headers, json={"seq": 1, "data": data}).status_code == status
    assert client.post(url, headers=headers, content=b'{}').status_code == 415
    assert client.get(url, headers=headers).json()["revision"] == 0


def test_independent_limits_expiry_rate_and_revocation(connection):
    client, headers, now, _ = connection
    for name, kind in [("x", "camera"), ("", "screen"), ("a" * 81, "lab"), ("\n", "lab")]:
        assert client.post(URL, headers=headers, json={"title": name, "kind": kind}).status_code == 422
    views = [begin(client, headers) for _ in range(SPEC["cloud"]["maxLivePerAccount"])]
    assert client.post(URL, headers=headers, json={"kind": "lab", "title": "x"}).status_code == 429
    def send(seq):
        return client.post(views[0] + "/frame", headers=headers, json={"seq": seq, "data": {**LAB, "seq": seq}})
    for i in range(1, 5):
        assert send(i).status_code == 200
    assert send(5).status_code == 429
    now[0] = 1
    assert send(6).status_code == 200
    now[0] = 44
    assert client.get(views[0] + "/frame", headers=headers).status_code == 200
    now[0] = 45
    assert len(client.get(URL, headers=headers).json()["items"]) == 1
    now[0] = 46
    assert client.get(views[0] + "/frame", headers=headers).status_code == 404
    assert not presentations.views
    now[0] = 0
    views[0] = begin(client, headers)
    for sec in range(30, 1800, 30):
        now[0] = sec
        assert send(sec).status_code == 200
    now[0] = 1800
    assert send(1800).status_code == 404
    assert client.post("/v1/auth/logout", headers=headers).status_code == 200
    assert client.get(URL, headers=headers).status_code == 401
