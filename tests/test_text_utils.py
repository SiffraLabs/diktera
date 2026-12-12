"""Unit tests for Diktera core text normalization, overlap stripping, and paths."""

from __future__ import annotations

import json
from pathlib import Path

from diktera.paths import get_cache_dir, get_config_dir, get_replacements_path
from diktera.text_utils import (
    ReplacementDictionary,
    WordToken,
    is_hallucination,
    near_same_word,
    strip_committed_overlap,
)


def test_word_token_norm_preserves_swedish_chars() -> None:
    tok = WordToken(start=0.0, end=0.5, word=" Åäö,!")
    assert tok.norm == "åäö"


def test_hallucination_filter() -> None:
    assert is_hallucination("Tack för att du tittade!")
    assert is_hallucination("Undertexter av SVT")
    assert is_hallucination("...")
    assert is_hallucination("   ")
    assert not is_hallucination("Hej och välkommen till Diktera")


def test_strip_committed_overlap() -> None:
    committed = ["hej", "hur", "mår", "du"]
    words = [
        WordToken(0.0, 0.2, " mår"),
        WordToken(0.2, 0.4, " du"),
        WordToken(0.4, 0.7, " idag"),
    ]
    stripped = strip_committed_overlap(words, committed)
    assert [w.norm for w in stripped] == ["idag"]


def test_near_same_word() -> None:
    assert near_same_word("claude", "claud")
    assert near_same_word("engelsk", "engelska")
    assert near_same_word("chatgpt", "gpt")
    assert not near_same_word("katt", "hund")


def test_replacement_dictionary_hot_reload(tmp_path: Path) -> None:
    dict_file = tmp_path / "replacements.json"
    dict_file.write_text(
        json.dumps({"SAS produkt": "SaaS-produkt", "SAAS": "SaaS", "Siffra Labs": "SiffraLabs"}),
        encoding="utf-8",
    )
    rd = ReplacementDictionary(dict_file)
    assert rd.apply("Vi bygger en sas produkt på Siffra Labs") == "Vi bygger en SaaS-produkt på SiffraLabs"
    assert rd.apply("Ren saas") == "Ren SaaS"

    # Update file and verify hot-reload
    dict_file.write_text(json.dumps({"dik tera": "Diktera"}), encoding="utf-8")
    # Force mtime bump in case filesystem granularity is 1s
    st = dict_file.stat()
    import os

    os.utime(dict_file, (st.st_atime + 2, st.st_mtime + 2))
    rd.reload_if_changed()
    assert rd.apply("Testar dik tera nu") == "Testar Diktera nu"


def test_paths_respect_env_vars(monkeypatch, tmp_path: Path) -> None:
    monkeypatch.setenv("DIKTERA_CONFIG_DIR", str(tmp_path / "cfg"))
    monkeypatch.setenv("DIKTERA_CACHE_DIR", str(tmp_path / "cache"))
    assert get_config_dir() == tmp_path / "cfg"
    assert get_cache_dir() == tmp_path / "cache"
    assert get_replacements_path() == tmp_path / "cfg" / "replacements.json"


def test_legacy_model_folder_is_adopted(tmp_path: Path) -> None:
    from diktera.paths import _adopt_legacy

    old = tmp_path / "DiktoFlow" / "models"
    (old / "m").mkdir(parents=True)
    new = tmp_path / "Diktera" / "models"
    assert _adopt_legacy(old, new) == new
    assert (new / "m").is_dir() and not old.exists()
    # Finns den nya redan rörs inget
    (old / "x").mkdir(parents=True)
    assert _adopt_legacy(old, new) == new
    assert (old / "x").is_dir()


def _motor_utan_konsol(cfg: Path, rad: str, motorlogg: Path | None = None, *argv: str) -> None:
    """Startar motorn som appen gör, dold och utan stdout och stderr, och skriver en rad i loggen."""
    import os
    import subprocess
    import sys

    kod = (
        f"import sys; sys.stdout = None; sys.stderr = None; sys.argv[1:] = {list(argv)!r}\n"
        "import diktera.server as s, logging\n"
        f"logging.getLogger('diktera').info({rad!r})\n"
    )
    env = dict(os.environ, DIKTERA_CONFIG_DIR=str(cfg), PYTHONPATH=os.pathsep.join(sys.path))
    env.pop("DIKTERA_MOTORLOGG", None)
    if motorlogg is not None:
        env["DIKTERA_MOTORLOGG"] = str(motorlogg)
    subprocess.run([sys.executable, "-c", kod], env=env, check=True, timeout=60)


def test_server_without_console_logs_to_file(tmp_path: Path) -> None:
    """Appen startar motorn dold, utan stdout och stderr; motorn ska då skriva loggen till en fil i stället för att hänga."""
    egen = tmp_path / "diktera-server.log"
    _motor_utan_konsol(tmp_path, "hej fran motorn", egen, "--port", "8775")
    text = egen.read_text(encoding="utf-8")
    assert "hej fran motorn" in text
    assert "startad, pid" in text and "--port 8775" in text


def test_andra_motorer_skriver_inte_over_dikteras_logg(tmp_path: Path) -> None:
    """SFLABS-P3-115: en motor som inte startas av Dikteras app (Anteckna, en provkopia) rör inte Dikteras motorlogg, och
    Dikteras egen motor behåller sin logg över en omstart."""
    egen = tmp_path / "diktera-server.log"
    _motor_utan_konsol(tmp_path, "forsta korningen", egen)
    _motor_utan_konsol(tmp_path, "anteckna", None, "--port", "51234")
    assert "anteckna" not in egen.read_text(encoding="utf-8")
    assert "anteckna" in (tmp_path / "diktera-server-andra.log").read_text(encoding="utf-8")
    _motor_utan_konsol(tmp_path, "efter omstarten", egen)
    text = egen.read_text(encoding="utf-8")
    assert text.index("forsta korningen") < text.index("efter omstarten")
    assert text.count("startad, pid") == 2


def test_stor_motorlogg_flyttas_undan(tmp_path: Path) -> None:
    """En logg över taket flyttas till diktera-server.1.log när motorn startar, så att filen inte växer utan slut."""
    from diktera.server import MOTORLOGG_MAX

    egen = tmp_path / "diktera-server.log"
    egen.write_text("gammal\n" + "x" * MOTORLOGG_MAX, encoding="utf-8")
    _motor_utan_konsol(tmp_path, "ny korning", egen)
    assert "ny korning" in egen.read_text(encoding="utf-8") and "gammal" not in egen.read_text(encoding="utf-8")
    assert (tmp_path / "diktera-server.1.log").read_text(encoding="utf-8").startswith("gammal")


def test_gammal_text_rensas_ur_motorloggen_vid_start(tmp_path: Path) -> None:
    """SFLABS-P2-118: text som motorer före 0.6.3 skrev i loggen och reservfilen byts mot antalet tecken när motorn
    startar, och allt annat i filerna står kvar."""
    egen = tmp_path / "diktera-server.log"
    reserv = tmp_path / "diktera-server.1.log"
    egen.write_bytes(
        "00:56:07 [INFO] Inspelning startad\r\n"
        "00:56:07 [INFO] -> Stream (176ms): 'Hemlig mening'\r\n"
        "00:56:08 [INFO] Final (80ms): \"det är Samis\"\r\n"
        "00:56:09 [ERROR] något gick fel\r\n".encode("utf-8")
    )
    reserv.write_text("10:00:00 [INFO] -> Stream (9ms): ' annan\\nrad'\n", encoding="utf-8")
    _motor_utan_konsol(tmp_path, "ny korning", egen)
    text = egen.read_bytes().decode("utf-8")
    assert "Hemlig" not in text and "Samis" not in text
    assert "00:56:07 [INFO] -> Stream (176ms): 13 tecken\r\n" in text
    assert "00:56:08 [INFO] Final (80ms): 12 tecken\r\n" in text
    assert "Inspelning startad" in text and "något gick fel" in text and "ny korning" in text
    assert reserv.read_text(encoding="utf-8") == "10:00:00 [INFO] -> Stream (9ms): 10 tecken\n"


def test_motorn_loggar_inte_dikterad_text(caplog) -> None:
    """SFLABS-P2-118: en hel diktering genom motorn ger bara tider och längder i loggen, aldrig texten."""
    import asyncio
    import logging

    import diktera.server as server

    class Strom:
        def __init__(self) -> None:
            self.steg = 0

        def reset(self) -> None:
            pass

        def feed_pcm16(self, data: bytes) -> None:
            pass

        def step(self):
            self.steg += 1
            return ("Hemlig mening" if self.steg == 1 else "", "", 12.0)

        def finish(self):
            return ("slutet är privat", 8.0)

    class Uttag:
        remote_address = ("127.0.0.1", 1)

        def __init__(self) -> None:
            self.skickat: list[dict] = []

        async def send(self, data: str) -> None:
            self.skickat.append(json.loads(data))

        def __aiter__(self):
            async def meddelanden():
                yield json.dumps({"type": "start"})
                yield b"\0\0" * 1600
                await asyncio.sleep(0.2)
                yield json.dumps({"type": "stop"})

            return meddelanden()

    original = server.create_streamer
    server.create_streamer = lambda *a, **k: Strom()
    try:
        uttag = Uttag()
        with caplog.at_level(logging.INFO, logger="diktera"):
            asyncio.run(server.handle_client(uttag, model=None, model_id="m", language="sv", chunk_seconds=0.1,
                                             initial_prompt="", replacements_path=None))
    finally:
        server.create_streamer = original
    assert [m["text"] for m in uttag.skickat if m["type"] == "commit"] == ["Hemlig mening", "slutet är privat"]
    loggen = caplog.text
    assert "Hemlig" not in loggen and "privat" not in loggen
    assert "Stream (12ms): 13 tecken" in loggen and "Final (8ms): 16 tecken" in loggen


def test_modellen_hamtas_i_fast_version(monkeypatch, tmp_path: Path) -> None:
    """SFLABS-P3-120: Pianissimo hämtas från en fast commit på Hugging Face, inte den senaste versionen."""
    import re

    import huggingface_hub

    import diktera.pianissimo as pianissimo

    snap = tmp_path / "snap"
    snap.mkdir()
    (snap / "config.json").write_text("{}", encoding="utf-8")
    anrop: list[tuple[str, dict]] = []

    def hamta(repo_id: str, **kw):
        anrop.append((repo_id, kw))
        return str(snap)

    monkeypatch.setattr(huggingface_hub, "snapshot_download", hamta)
    monkeypatch.setenv("DIKTERA_CACHE_DIR", str(tmp_path / "cache"))
    pianissimo._ensure_local_model_dir(pianissimo.DEFAULT_PIANISSIMO_MODEL, "int8")
    pianissimo._ensure_local_model_dir("annan/modell", "int8")
    assert re.fullmatch(r"[0-9a-f]{40}", pianissimo.DEFAULT_PIANISSIMO_REVISION)
    assert anrop[0] == ("KlangAI/pianissimo-sv-onnx", {"revision": pianissimo.DEFAULT_PIANISSIMO_REVISION,
                                                      "allow_patterns": ["*.json", "vocab.txt", "*.int8.onnx*"]})
    assert anrop[1][1]["revision"] is None


def test_motorn_nekar_webbsidor_men_inte_appen(monkeypatch) -> None:
    """SFLABS-P3-120: en anslutning med Origin-rubrik (en webbsida) nekas med 403; Dikteras app och Anteckna skickar
    ingen Origin och kommer in som förut."""
    import argparse
    import asyncio
    import socket

    import websockets
    from websockets.asyncio.client import connect

    import diktera.server as server

    monkeypatch.setattr(server, "load_backend", lambda args: (None, "m"))
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        port = s.getsockname()[1]
    args = argparse.Namespace(backend="pianissimo", chunk_ms=None, host="127.0.0.1", port=port, language="sv",
                              prompt="", replacements="")

    async def prova() -> None:
        motor = asyncio.create_task(server.run_server(args))
        for _ in range(100):
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=0.1):
                    break
            except OSError:
                await asyncio.sleep(0.05)
        try:
            for origin in ("https://evil.example", "http://127.0.0.1:8765", "null"):
                try:
                    async with connect(f"ws://127.0.0.1:{port}", origin=origin):
                        raise AssertionError(f"{origin} släpptes in")
                except websockets.InvalidStatus as fel:
                    assert fel.response.status_code == 403, origin
            async with connect(f"ws://127.0.0.1:{port}") as ws:
                assert json.loads(await ws.recv())["type"] == "ready"
        finally:
            motor.cancel()

    asyncio.run(prova())
