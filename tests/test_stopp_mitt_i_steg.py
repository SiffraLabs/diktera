"""Knappen släpps medan motorn känner igen: orden som det steget skriver ut kommer ändå fram, före sista delen."""

from __future__ import annotations

import asyncio
import json
import threading
import time

from diktera import server


class Strom:
    """Låtsasström: första steget tar 0,3 s och skriver ut "två ord", slutigenkänningen ger "sista"."""

    def __init__(self) -> None:
        self.steg_borjat = threading.Event()
        self.steg = 0

    def reset(self) -> None:
        pass

    def feed_pcm16(self, pcm: bytes) -> None:
        pass

    def step(self) -> tuple[str, str, float]:
        self.steg += 1
        if self.steg > 1:
            return "", "", 0.0
        self.steg_borjat.set()
        time.sleep(0.3)
        return " två ord", "", 300.0

    def finish(self) -> tuple[str, float]:
        return " sista ", 10.0


class Anslutning:
    remote_address = ("127.0.0.1", 1)

    def __init__(self, strom: Strom) -> None:
        self.ut: list[dict] = []
        self.strom = strom

    async def send(self, text: str) -> None:
        self.ut.append(json.loads(text))

    def __aiter__(self):
        return self._meddelanden()

    async def _meddelanden(self):
        yield json.dumps({"type": "start"})
        yield b"\x00\x00" * 1600
        while not self.strom.steg_borjat.is_set():  # stoppet kommer när steget har börjat
            await asyncio.sleep(0.01)
        yield json.dumps({"type": "stop"})
        while not any(m["type"] == "done" for m in self.ut):
            await asyncio.sleep(0.01)


def test_orden_fran_steget_som_pagick_nar_knappen_slapptes_skickas(monkeypatch) -> None:
    strom = Strom()
    monkeypatch.setattr(server, "create_streamer", lambda *a, **k: strom)
    ws = Anslutning(strom)
    asyncio.run(server.handle_client(ws, None, "prov", "sv", 0.15, "", None))
    texter = [m["text"] for m in ws.ut if m["type"] == "commit"]
    assert texter == [" två ord", " sista "]
    assert ws.ut[-1]["type"] == "done"
