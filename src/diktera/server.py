"""Local WebSocket streaming transcription server for Diktera."""

from __future__ import annotations

import argparse
import ast
import asyncio
import json
import logging
import os
import re
import sys
import time
from pathlib import Path

MOTORLOGG = "DIKTERA_MOTORLOGG"  # Dikteras app anger här filen för sin egen motors logg
MOTORLOGG_MAX = 2_000_000  # byte; en större logg flyttas till <namn>.1.log när motorn startar
# Rader där motorer före 0.6.3 skrev den dikterade texten: "-> Stream (145ms): 'text'" och "Final (80ms): 'text'"
_TEXTRAD = re.compile(r"^(.*?(?:-> Stream|Final) \(\d+ms\)): ('.*'|\".*\")(\r?\n?)$")


def _motorlogg() -> Path:
    """Dikteras app sätter DIKTERA_MOTORLOGG när den startar sin motor (diktera-server.log bredvid inställningarna). En
    motor som startas av något annat (Anteckna, en provkopia, för hand) skriver i diktera-server-andra.log, så att den
    inte skriver över Dikteras egen motors logg."""
    from .paths import get_config_dir

    if egen := os.environ.get(MOTORLOGG):
        return Path(egen)
    return get_config_dir() / "diktera-server-andra.log"


def _tecken(rad_text: str) -> str:
    try:
        return f"{len(ast.literal_eval(rad_text))} tecken"
    except (ValueError, SyntaxError):
        return "text borttagen"


def _rensa_text(fil: Path) -> None:
    """Motorer före 0.6.3 skrev den dikterade texten i loggen. Står sådana rader kvar i filen byts texten mot antalet
    tecken, så att bara tider och längder blir kvar. Filen skrivs bara om när något hittats."""
    try:
        with open(fil, encoding="utf-8", errors="surrogateescape", newline="") as f:
            rader = f.readlines()
    except OSError:
        return
    nya = []
    for rad in rader:
        if m := _TEXTRAD.match(rad):
            rad = f"{m.group(1)}: {_tecken(m.group(2))}{m.group(3)}"
        nya.append(rad)
    if nya == rader:
        return
    try:
        with open(fil, "w", encoding="utf-8", errors="surrogateescape", newline="") as f:
            f.writelines(nya)
    except OSError:
        pass


def _ensure_streams() -> None:
    """Startar appen motorn utan konsol saknas stdout och stderr, och loggen och Hugging Face förloppsmätare får
    motorn att hänga. Då skrivs allt till motorns loggfil (_motorlogg). Filen fylls på, med en rad när motorn startar,
    så att förra körningens logg finns kvar efter en omstart. Text som äldre motorer skrev i loggen och dess reservfil
    tas bort först (_rensa_text)."""
    if sys.stdout is not None and sys.stderr is not None:
        return
    os.environ.setdefault("HF_HUB_DISABLE_PROGRESS_BARS", "1")
    from . import __version__

    try:
        fil = _motorlogg()
        fil.parent.mkdir(parents=True, exist_ok=True)
        reserv = fil.with_name(f"{fil.stem}.1{fil.suffix}")
        _rensa_text(fil)
        _rensa_text(reserv)
        try:
            if fil.stat().st_size > MOTORLOGG_MAX:
                os.replace(fil, reserv)
        except OSError:
            pass  # finns inte än, eller hålls öppen av en annan motor: fyll på ändå
        stream = open(fil, "a", encoding="utf-8", buffering=1)
        stream.write(
            f"\n==== {time.strftime('%Y-%m-%d %H:%M:%S')} Diktera {__version__} startad, pid {os.getpid()}: "
            f"{' '.join(sys.argv[1:]) or '(utan argument)'} ====\n"
        )
    except OSError:
        stream = open(os.devnull, "w", encoding="utf-8")
    if sys.stdout is None:
        sys.stdout = stream
    if sys.stderr is None:
        sys.stderr = stream


_ensure_streams()

import websockets  # noqa: E402

from . import __version__  # noqa: E402
from .pianissimo import (  # noqa: E402
    DEFAULT_PIANISSIMO_MODEL,
    PianissimoStreamingTranscriber,
    load_pianissimo_model,
)
from .whisper_backend import (  # noqa: E402
    DEFAULT_WHISPER_MODEL,
    WhisperStreamingTranscriber,
    load_whisper_model,
)

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(message)s",
    datefmt="%H:%M:%S",
)
log = logging.getLogger("diktera")


def load_backend(args: argparse.Namespace):
    if args.backend == "pianissimo":
        model_id = args.model or DEFAULT_PIANISSIMO_MODEL
        device = args.device or "cpu"
        t0 = time.perf_counter()
        log.info("Laddar Pianissimo-sv %s (%s, int8, %d trådar)...", model_id, device, args.threads)
        model = load_pianissimo_model(
            model_id=model_id,
            device=device,
            quantization="int8",
            cpu_threads=args.threads,
        )
        log.info("Pianissimo-sv laddad & uppvärmd på %.2fs! Redo för diktering.", time.perf_counter() - t0)
        return model, model_id

    model_id = args.model or DEFAULT_WHISPER_MODEL
    device = args.device or "cuda"
    t0 = time.perf_counter()
    log.info("Laddar Whisper-modell %s (%s, %s)...", model_id, device, args.compute_type)
    model = load_whisper_model(
        model_id=model_id,
        device=device,
        compute_type=args.compute_type,
        language=args.language,
    )
    log.info("Whisper laddad & uppvärmd på %.2fs! Redo för diktering.", time.perf_counter() - t0)
    return model, model_id


def create_streamer(
    backend: str,
    model,
    language: str,
    chunk_seconds: float,
    initial_prompt: str,
    replacements_path: str | None,
):
    if backend == "pianissimo":
        return PianissimoStreamingTranscriber(
            model=model,
            min_chunk_seconds=chunk_seconds,
            replacements_path=replacements_path,
        )
    return WhisperStreamingTranscriber(
        model=model,
        language=language,
        min_chunk_seconds=chunk_seconds,
        initial_prompt=initial_prompt,
        replacements_path=replacements_path,
    )


async def handle_client(
    websocket: websockets.ServerConnection,
    model,
    model_id: str,
    language: str,
    chunk_seconds: float,
    initial_prompt: str,
    replacements_path: str | None,
    backend: str = "pianissimo",
) -> None:
    peer = websocket.remote_address
    log.info("Klient ansluten: %s", peer)

    streamer = create_streamer(
        backend, model, language, chunk_seconds, initial_prompt, replacements_path
    )
    active = False
    new_audio = asyncio.Event()
    infer_lock = asyncio.Lock()
    loop = asyncio.get_running_loop()

    async def infer_worker() -> None:
        while True:
            await new_audio.wait()
            new_audio.clear()
            if not active:
                continue
            async with infer_lock:
                if not active:
                    continue
                committed, tentative, infer_ms = await loop.run_in_executor(None, streamer.step)
                # Orden som steget skrev ut skickas också när knappen släppts medan steget pågick: motorn räknar dem
                # som skrivna, så slutigenkänningen (finish, som väntar på låset) tar inte med dem igen.
                if committed:
                    log.info("-> Stream (%.0fms): %d tecken", infer_ms, len(committed))
                    await websocket.send(json.dumps({"type": "commit", "text": committed}))
                if not active:
                    continue
                if tentative:
                    await websocket.send(json.dumps({"type": "partial", "text": tentative}))

    worker_task = asyncio.create_task(infer_worker())

    await websocket.send(
        json.dumps(
            {
                "type": "ready",
                "version": __version__,
                "model": f"{backend}:{model_id}",
                "language": language,
            }
        )
    )

    try:
        async for message in websocket:
            if isinstance(message, str):
                try:
                    payload = json.loads(message)
                except json.JSONDecodeError:
                    continue

                msg_type = payload.get("type")
                if msg_type == "start":
                    async with infer_lock:
                        streamer.reset()
                        active = True
                    log.info("Inspelning startad")
                elif msg_type == "stop":
                    if active:
                        active = False
                        async with infer_lock:
                            tail, infer_ms = await loop.run_in_executor(None, streamer.finish)
                        if tail:
                            log.info("Final (%.0fms): %d tecken", infer_ms, len(tail))
                            await websocket.send(json.dumps({"type": "commit", "text": tail}))
                        await websocket.send(json.dumps({"type": "done"}))
                        log.info("Inspelning stoppad")
                elif msg_type == "ping":
                    await websocket.send(json.dumps({"type": "pong"}))

            elif isinstance(message, bytes):
                if not active:
                    continue
                streamer.feed_pcm16(message)
                new_audio.set()

    except websockets.ConnectionClosed:
        pass
    finally:
        active = False
        worker_task.cancel()
        try:
            await worker_task
        except asyncio.CancelledError:
            pass
        log.info("Klient frånkopplad: %s", peer)


async def run_server(args: argparse.Namespace) -> None:
    model, model_id = load_backend(args)
    chunk_ms = args.chunk_ms if args.chunk_ms is not None else (150 if args.backend == "pianissimo" else 300)

    async def handler(ws: websockets.ServerConnection) -> None:
        await handle_client(
            ws,
            model=model,
            model_id=model_id,
            language=args.language,
            chunk_seconds=chunk_ms / 1000.0,
            initial_prompt=args.prompt,
            replacements_path=args.replacements or None,
            backend=args.backend,
        )

    async with websockets.serve(
        handler,
        args.host,
        args.port,
        max_size=2**22,
        # Bara program på datorn (Dikteras app, Anteckna) får ansluta. En webbläsare skickar alltid en Origin-rubrik,
        # så en webbsida som försöker nå motorn på 127.0.0.1 nekas med 403.
        origins=[None],
        ping_interval=20,
        ping_timeout=20,
    ):
        log.info("Diktera %s lyssnar på ws://%s:%d (%s)", __version__, args.host, args.port, args.backend)
        await asyncio.Future()


def main() -> None:
    parser = argparse.ArgumentParser(
        prog="diktera-server",
        description="Diktera – Lokal live-streamande diktering på svenska (Pianissimo-sv / KB-Whisper)",
    )
    parser.add_argument("--version", action="version", version=f"Diktera {__version__}")
    parser.add_argument(
        "--backend",
        default="pianissimo",
        choices=["pianissimo", "whisper"],
        help="ASR-motor: pianissimo (standard, CPU int8, 0 MB VRAM) eller whisper (KB-Whisper på GPU)",
    )
    parser.add_argument("--model", default="", help="Valfritt Hugging Face model-ID eller lokal sökväg")
    parser.add_argument("--device", default="", choices=["", "cuda", "cpu"], help="Enhet (auto: cpu för pianissimo, cuda för whisper)")
    parser.add_argument("--threads", type=int, default=4, help="Antal CPU-trådar för Pianissimo (standard: 4)")
    parser.add_argument("--compute-type", default="int8_float16", help="CTranslate2 compute type för whisper-backend")
    parser.add_argument("--language", default="sv", help="Språkkod (standard: sv)")
    parser.add_argument("--host", default="127.0.0.1", help="Bind-adress (standard: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=8765, help="Port (standard: 8765)")
    parser.add_argument("--chunk-ms", type=int, default=None, help="Intervall i ms (standard: 150 för pianissimo, 300 för whisper)")
    parser.add_argument("--prompt", default="", help="Valfri initial prompt för whisper-backend")
    parser.add_argument("--replacements", default="", help="Sökväg till replacements.json (standard: %APPDATA%/Diktera/replacements.json)")
    args = parser.parse_args()

    try:
        asyncio.run(run_server(args))
    except KeyboardInterrupt:
        log.info("Avslutar Diktera-server.")


if __name__ == "__main__":
    main()
