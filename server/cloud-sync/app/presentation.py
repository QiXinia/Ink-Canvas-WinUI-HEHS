"""Short-lived, same-account live views. Only the newest independent frame is retained."""
import asyncio
from base64 import b64decode
from binascii import Error as Base64Error
from collections import deque
from contextlib import suppress
from dataclasses import dataclass, field
from io import BytesIO
import json
import math
import re
import time
from typing import Callable
import uuid

from fastapi import APIRouter, Depends, HTTPException, Query, Request
from PIL import Image, UnidentifiedImageError
from starlette.concurrency import run_in_threadpool

MAX_JPEG = 512 * 1024
MAX_LAB = 64 * 1024
MAX_IDLE = 45
LIFETIME = 30 * 60
MAX_SEQ = 2147483647
MAX_VIEWS = 64
MAX_PER_USER = 4
BAD_CHARACTERS = re.compile(r"[\x00-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069\ud800-\udfff]")


def invalid():
    raise HTTPException(422, "Invalid presentation data")


def label(value, limit, empty=False):
    if (type(value) is not str or len(value) > limit or (not empty and not value.strip())
            or BAD_CHARACTERS.search(value)):
        invalid()


def finite_series(values, length):
    if (type(values) is not list or len(values) != length or
            any(type(v) not in (int, float) or not -1e12 <= v <= 1e12 or not math.isfinite(v) for v in values)):
        invalid()


def validate_lab(data, seq):
    if type(data) is not dict or set(data) != {"v", "seq", "title", "running", "xName", "xUnit", "x", "channels"}:
        invalid()
    if (type(data["v"]) is not int or data["v"] != 1 or type(data["running"]) is not bool
            or type(data["seq"]) is not int or data["seq"] != seq):
        invalid()
    label(data["title"], 80)
    label(data["xName"], 32)
    label(data["xUnit"], 16, empty=True)
    if type(data["x"]) is not list or not 1 <= len(data["x"]) <= 256:
        invalid()
    length = len(data["x"])
    finite_series(data["x"], length)
    if type(data["channels"]) is not list or not 1 <= len(data["channels"]) <= 6:
        invalid()
    for channel in data["channels"]:
        if type(channel) is not dict or set(channel) != {"name", "unit", "values"}:
            invalid()
        label(channel["name"], 32)
        label(channel["unit"], 16, empty=True)
        finite_series(channel["values"], length)
    if len(json.dumps(data, separators=(",", ":"), ensure_ascii=False).encode()) > MAX_LAB:
        raise HTTPException(413, "Experiment frame too large")


def validate_screen(data):
    if type(data) is not str:
        invalid()
    if len(data) > ((MAX_JPEG + 2) // 3) * 4:
        raise HTTPException(413, "Screen frame too large")
    try:
        image = b64decode(data, validate=True)
        if len(image) > MAX_JPEG:
            raise HTTPException(413, "Screen frame too large")
        if not image.startswith(b"\xff\xd8\xff") or not image.endswith(b"\xff\xd9"):
            invalid()
        with Image.open(BytesIO(image), formats=["JPEG"]) as frame:
            if max(frame.size) > 4096 or frame.width * frame.height > 8388608:
                raise HTTPException(413, "Screen dimensions too large")
            frame.draft("RGB", (256, 256))
            frame.load()
    except (ValueError, Base64Error, UnidentifiedImageError, Image.DecompressionBombError, OSError, SyntaxError):
        invalid()


def unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        invalid()
    return result


async def read_object(request: Request, limit: int, fields: set):
    if request.headers.get("content-type", "").split(";")[0].strip().lower() != "application/json":
        raise HTTPException(415, "Expected JSON")
    raw = bytearray()
    async for chunk in request.stream():
        if len(chunk) + len(raw) > limit:
            raise HTTPException(413, "Presentation request too large")
        raw.extend(chunk)
    try:
        data = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_object)
    except (ValueError, RecursionError):
        invalid()
    if type(data) is not dict or set(data) != fields:
        invalid()
    return data


@dataclass
class LiveView:
    owner: str
    kind: str
    title: str
    created: float
    last_frame: float
    id: str = field(default_factory=lambda: uuid.uuid4().hex)
    revision: int = 0
    data: str | dict | None = None
    attempts: deque = field(default_factory=deque)

    def info(self):
        return {"id": self.id, "title": self.title, "kind": self.kind, "revision": self.revision}


class Presentations:
    """All state transitions are synchronous on the app loop. Decoding does not hold a session lock."""
    def __init__(self, clock: Callable = time.monotonic):
        self.clock = clock
        self.views: dict[str, LiveView] = {}

    def prune(self):
        now = self.clock()
        for key, view in list(self.views.items()):
            if now - view.last_frame >= MAX_IDLE or now - view.created >= LIFETIME:
                del self.views[key]

    async def sweep(self):
        while True:
            await asyncio.sleep(5)
            self.prune()

    async def shutdown(self, task):
        task.cancel()
        with suppress(asyncio.CancelledError):
            await task
        self.views.clear()

    def own(self, owner):
        self.prune()
        return [v for v in self.views.values() if v.owner == owner]

    def get(self, owner, key):
        self.prune()
        view = self.views.get(key)
        if view is None or view.owner != owner:
            raise HTTPException(404, "Presentation unavailable")
        return view

    def start(self, owner, kind, title):
        if kind not in ("screen", "lab"):
            invalid()
        label(title, 80)
        if len(self.own(owner)) >= MAX_PER_USER or len(self.views) >= MAX_VIEWS:
            raise HTTPException(429, "Presentation limit reached")
        now = self.clock()
        view = LiveView(owner, kind, title.strip(), now, now)
        self.views[view.id] = view
        return view.info()

    def reserve(self, view):
        now = self.clock()
        while view.attempts and view.attempts[0] <= now - 1:
            view.attempts.popleft()
        if len(view.attempts) >= 4:
            raise HTTPException(429, "Frame rate exceeded", headers={"Retry-After": "1"})
        view.attempts.append(now)

    def publish(self, owner, key, seq, data):
        view = self.get(owner, key)
        if seq <= view.revision:
            raise HTTPException(409, "Stale frame")
        view.data = data
        view.last_frame = self.clock()
        view.revision = seq
        return {"revision": seq}


def presentation_router(store, current_user):
    router = APIRouter(prefix="/v1/presentations")

    @router.post("")
    async def start(request: Request, user=Depends(current_user)):
        data = await read_object(request, 4096, {"kind", "title"})
        return store.start(user.id, data["kind"], data["title"])

    @router.get("")
    async def index(user=Depends(current_user)):
        return {"items": [v.info() for v in store.own(user.id)]}

    @router.get("/{key}/frame")
    async def latest(key: str, after: int = Query(0, ge=0, le=MAX_SEQ), user=Depends(current_user)):
        view = store.get(user.id, key)
        return {"revision": view.revision, "data": view.data if view.revision > after else None}

    @router.post("/{key}/frame")
    async def frame(key: str, request: Request, user=Depends(current_user)):
        view = store.get(user.id, key)
        store.reserve(view)
        limit = MAX_LAB + 512 if view.kind == "lab" else 4 * ((MAX_JPEG + 2) // 3) + 512
        body = await read_object(request, limit, {"seq", "data"})
        seq, data = body["seq"], body["data"]
        if type(seq) is not int or not 1 <= seq <= MAX_SEQ:
            invalid()
        if view.kind == "lab":
            validate_lab(data, seq)
        else:
            await run_in_threadpool(validate_screen, data)
        # A stop, expiry or a newer upload can win the race while the decoder is running.
        return store.publish(user.id, key, seq, data)

    @router.post("/{key}/stop")
    async def stop(key: str, user=Depends(current_user)):
        view = store.get(user.id, key)
        del store.views[view.id]
        return {"stopped": True}

    return router
