"""LocalAgreement-2 streaming transcriber powered by KlangAI/pianissimo-sv-onnx."""

from __future__ import annotations

import os
import shutil
import threading
import time
from dataclasses import replace
from pathlib import Path

import numpy as np
import onnx_asr

from .paths import get_cache_dir
from .text_utils import (
    SAMPLE_RATE,
    Punkter,
    ReplacementDictionary,
    WordToken,
    is_hallucination,
    near_same_word,
    strip_committed_overlap,
    tyst_paus,
    vanliga_ord,
)

DEFAULT_PIANISSIMO_MODEL = "KlangAI/pianissimo-sv-onnx"
# Under den här ljudnivån (rms, cirka −70 dBFS) är mikrofonen avstängd eller död, och ljudet känns inte igen. Tal på
# låg nivå känns igen lika bra som på full nivå, och modellen skriver inget av rent brus, så spärren ligger så lågt.
# Förut låg den på 0,003 (cirka −50 dBFS), och en tyst mikrofon gav då ingen text alls.
TYST_RMS = 0.0003
# Modellen hämtas i en fast version (commit på Hugging Face, 2026-10-01), inte den senaste: en ändring i förrådet når
# ingen förrän vi bytt hashen här och provat den nya versionen.
DEFAULT_PIANISSIMO_REVISION = "63730c6021234f26b9bbae9a07a04fec39e7a52e"


def _ensure_local_model_dir(model_id: str, quantization: str | None, revision: str | None = None) -> Path:
    """Download and flatten HF snapshot files so ONNX Runtime can load external .data weights."""
    from huggingface_hub import snapshot_download

    allow = ["*.json", "vocab.txt"]
    if quantization:
        allow.append(f"*.{quantization}.onnx*")
    else:
        allow.extend(["encoder-model.onnx", "encoder-model.onnx.data", "decoder_joint-model.onnx"])

    if revision is None and model_id == DEFAULT_PIANISSIMO_MODEL:
        revision = DEFAULT_PIANISSIMO_REVISION
    snap = Path(snapshot_download(model_id, revision=revision, allow_patterns=allow))
    safe_name = model_id.replace("/", "__")
    suffix = f"-{quantization}" if quantization else ""
    target_dir = get_cache_dir() / f"{safe_name}{suffix}"
    target_dir.mkdir(parents=True, exist_ok=True)

    for src_file in snap.iterdir():
        if not src_file.is_file():
            continue
        dst = target_dir / src_file.name
        if not dst.exists():
            resolved = src_file.resolve()
            try:
                os.link(resolved, dst)
            except OSError:
                shutil.copy2(resolved, dst)
    return target_dir


def load_pianissimo_model(
    model_id: str = DEFAULT_PIANISSIMO_MODEL,
    device: str = "cpu",
    quantization: str | None = "int8",
    cpu_threads: int = 4,
):
    """Load KlangAI/pianissimo-sv-onnx (int8 on CPU = ~180 ms/step, 0 MB VRAM)."""
    import onnxruntime as ort

    local_dir = _ensure_local_model_dir(model_id, quantization)
    providers = (
        ["CUDAExecutionProvider", "CPUExecutionProvider"]
        if device == "cuda"
        else ["CPUExecutionProvider"]
    )
    so = ort.SessionOptions()
    so.intra_op_num_threads = cpu_threads
    so.inter_op_num_threads = 1
    model = onnx_asr.load_model(
        model_id,
        path=str(local_dir),
        quantization=quantization,
        providers=providers,
        sess_options=so,
    ).with_timestamps()

    # Warmup ONNX Runtime session
    dummy = np.zeros(int(0.5 * SAMPLE_RATE), dtype=np.float32)
    model.recognize(dummy, sample_rate=SAMPLE_RATE)
    try:
        model.diktera_vanliga_ord = vanliga_ord(local_dir / "vocab.txt")
    except AttributeError:
        pass  # då får bara småorden liten bokstav, som förut
    return model


def _tokens_to_words(tokens: list[str], timestamps: list[float], offset: float) -> list[WordToken]:
    # (start, sista tokens tid, sista bokstavens tid, text): punkten är en egen token som hamnar i tystnaden efter
    # ordet, så ljudet i ordet slutar vid sista token med en bokstav eller siffra
    raw_words: list[tuple[float, float, float, str]] = []
    cur_text = ""
    cur_start = 0.0
    cur_last_ts = 0.0
    cur_tal_ts = 0.0
    for tok, ts in zip(tokens, timestamps):
        if not tok:
            continue
        t_abs = offset + float(ts)
        if not cur_text or tok[0].isspace():
            if cur_text:
                raw_words.append((cur_start, cur_last_ts, cur_tal_ts, cur_text))
            cur_text = tok
            cur_start = t_abs
            cur_last_ts = t_abs
            cur_tal_ts = t_abs
        else:
            cur_text += tok
            cur_last_ts = t_abs
            if any(c.isalnum() for c in tok):
                cur_tal_ts = t_abs
    if cur_text:
        raw_words.append((cur_start, cur_last_ts, cur_tal_ts, cur_text))

    words: list[WordToken] = []
    for i, (start, last_ts, tal_ts, text) in enumerate(raw_words):
        if i + 1 < len(raw_words):
            next_start = raw_words[i + 1][0]
            end = max(last_ts + 0.08, min(next_start, last_ts + 0.25))
        else:
            end = last_ts + 0.14
        words.append(WordToken(start=start, end=end, word=text, talslut=tal_ts + 0.08))
    return words


class PianissimoStreamingTranscriber:
    """Ultra-low-latency LocalAgreement-2 streamer using KlangAI/pianissimo-sv-onnx."""

    def __init__(
        self,
        model,
        min_chunk_seconds: float = 0.18,
        edge_margin_seconds: float = 0.24,
        force_commit_age_seconds: float = 0.90,
        max_buffer_seconds: float = 8.0,
        rms_threshold: float = TYST_RMS,
        replacements_path: str | Path | None = None,
    ) -> None:
        self.model = model
        self.min_chunk_seconds = min_chunk_seconds
        self.edge_margin_seconds = edge_margin_seconds
        self.force_commit_age_seconds = force_commit_age_seconds
        self.max_buffer_seconds = max_buffer_seconds
        self.rms_threshold = rms_threshold
        self.dictionary = ReplacementDictionary(replacements_path)
        self.punkter = Punkter(vanliga=getattr(model, "diktera_vanliga_ord", frozenset()))
        self._lock = threading.Lock()
        self.reset()

    def reset(self) -> None:
        self.dictionary.reload_if_changed()
        with self._lock:
            self.audio_buffer = np.zeros(0, dtype=np.float32)
            self.buffer_time_offset: float = 0.0
            self.last_committed_end: float = 0.0
            self.last_hypothesis: list[WordToken] = []
            self.committed_norms: list[str] = []
            self.has_emitted_any: bool = False
            self.samples_since_last_infer: int = 0
            self.forra_ord: WordToken | None = None
            self.punkter.reset()

    def feed_pcm16(self, pcm_bytes: bytes) -> None:
        if not pcm_bytes:
            return
        samples = np.frombuffer(pcm_bytes, dtype=np.int16).astype(np.float32) / 32768.0
        with self._lock:
            self.audio_buffer = np.concatenate((self.audio_buffer, samples))
            self.samples_since_last_infer += len(samples)

    def _recognize_snapshot(
        self,
        audio: np.ndarray,
        offset: float,
        last_committed_end: float,
        committed_norms: list[str],
    ) -> tuple[list[WordToken], float, str]:
        """Orden efter det som redan skrivits, tiden, och tecknet (. ? !) som modellen nu sätter efter det sista
        skrivna ordet. Ett ord skrivs ofta innan modellen hört pausen efter det, och först i en senare igenkänning får
        det sin punkt eller sitt frågetecken; utan tecknet blev bara nästa ords stora bokstav kvar."""
        t0 = time.perf_counter()
        if len(audio) < int(0.15 * SAMPLE_RATE):
            return [], 0.0, ""

        rms = float(np.sqrt(np.mean(audio**2)))
        if rms < self.rms_threshold:
            return [], 0.0, ""

        res = self.model.recognize(audio, sample_rate=SAMPLE_RATE)
        alla = _tokens_to_words(res.tokens, res.timestamps, offset)
        words = alla

        if last_committed_end > 0.0:
            words = [w for w in words if w.start >= last_committed_end - 0.06]

        words = strip_committed_overlap(words, committed_norms)

        while words and committed_norms and near_same_word(words[0].norm, committed_norms[-1]):
            words.pop(0)

        # Orden som är kvar är slutet av alla; ordet före dem är det sista skrivna, om modellen hörde det likadant
        efter = ""
        k = len(alla) - len(words)
        if committed_norms and k > 0 and near_same_word(alla[k - 1].norm, committed_norms[-1]):
            tecken = alla[k - 1].word.strip()[-1:]
            efter = tecken if tecken in ".?!" else ""

        elapsed_ms = (time.perf_counter() - t0) * 1000.0
        return words, elapsed_ms, efter

    def _i_efterhand(self, efter: str) -> str:
        """Modellen har satt efter (. ? !) på det senast skrivna ordet, som skrevs utan tecken. Frågetecken och
        utropstecken skrivs direkt (före nästa ord); en punkt hålls tillbaka som andra punkter (Punkter), så att den
        bara står kvar vid en längre paus och annars bara ger liten bokstav på nästa vanliga ord."""
        forra = self.forra_ord
        if not efter or forra is None:
            return ""
        karna = forra.word.strip()
        if not karna or karna[-1] in ".?!…:;,":
            return ""
        self.forra_ord = replace(forra, word=forra.word.rstrip() + efter)
        if efter in "?!":
            return efter
        if karna.isalpha() and len(karna) >= 2:
            self.punkter.vantar = True
        return ""

    def _paus_fore(self, ord_: WordToken) -> float | None:
        """Tystnaden mellan förra skrivna ordet och det här, mätt i ljudet (tidsstämplarna om ljudet är borta)."""
        forra = self.forra_ord
        if forra is None:
            return None
        fran = forra.talslut if forra.talslut is not None else forra.end
        # Ordets tidsstämpel ligger strax före ljudet; tystnaden räknas fram till 0,24 s efter den
        paus = tyst_paus(self.audio_buffer, self.buffer_time_offset, fran, ord_.start + 0.24)
        return paus if paus is not None else max(0.0, ord_.start - fran)

    def _med_punkter(self, tokens: list[WordToken]) -> str:
        """Orden med punkt bara vid längre pauser (Punkter i text_utils)."""
        delar = []
        for t in tokens:
            delar.append(self.punkter.ord(t.word, self._paus_fore(t) if self.punkter.vantar else None))
            self.forra_ord = t
        return "".join(delar)

    def _format_emission(self, tokens: list[WordToken]) -> str:
        raw = "".join(t.word for t in tokens)
        if is_hallucination(raw):
            return ""
        raw = self.dictionary.apply(self._med_punkter(tokens))
        if not self.has_emitted_any:
            raw = raw.lstrip()
        else:
            if raw and not raw[0].isspace() and raw[0] not in ".,!?;:)":
                raw = " " + raw
        if raw:
            self.has_emitted_any = True
            for t in tokens:
                if t.norm:
                    self.committed_norms.append(t.norm)
            if len(self.committed_norms) > 32:
                self.committed_norms = self.committed_norms[-32:]
        return raw

    def _maybe_trim_buffer_locked(self) -> None:
        buf_duration = len(self.audio_buffer) / SAMPLE_RATE
        if buf_duration <= self.max_buffer_seconds:
            return
        cut_abs = self.last_committed_end - 0.8
        cut_rel = cut_abs - self.buffer_time_offset
        if cut_rel > 1.2:
            cut_samples = min(int(cut_rel * SAMPLE_RATE), len(self.audio_buffer))
            self.audio_buffer = self.audio_buffer[cut_samples:]
            self.buffer_time_offset += cut_samples / SAMPLE_RATE

    def step(self) -> tuple[str, str, float]:
        min_samples = int(self.min_chunk_seconds * SAMPLE_RATE)
        with self._lock:
            if self.samples_since_last_infer < min_samples or len(self.audio_buffer) < min_samples:
                return "", "", 0.0
            self.samples_since_last_infer = 0
            audio_snap = self.audio_buffer.copy()
            offset_snap = self.buffer_time_offset
            last_committed_snap = self.last_committed_end
            committed_norms_snap = list(self.committed_norms)

        audio_end = offset_snap + (len(audio_snap) / SAMPLE_RATE)
        current_words, infer_ms, efter = self._recognize_snapshot(
            audio_snap, offset_snap, last_committed_snap, committed_norms_snap
        )

        with self._lock:
            fore = self._i_efterhand(efter)
            if not current_words:
                self.last_hypothesis = []
                return fore, "", infer_ms

            safe_cutoff = audio_end - self.edge_margin_seconds
            agree_count = 0
            for prev_w, curr_w in zip(self.last_hypothesis, current_words):
                if curr_w.end > safe_cutoff:
                    break
                if prev_w.norm and prev_w.norm == curr_w.norm:
                    agree_count += 1
                else:
                    break

            force_cutoff = audio_end - self.force_commit_age_seconds
            age_count = 0
            for curr_w in current_words:
                if curr_w.end <= force_cutoff:
                    age_count += 1
                else:
                    break

            commit_count = max(agree_count, age_count)
            committed_tokens = current_words[:commit_count]
            remaining_tokens = current_words[commit_count:]

            emitted = fore
            if committed_tokens:
                self.last_committed_end = committed_tokens[-1].end
                emitted += self._format_emission(committed_tokens)
                self._maybe_trim_buffer_locked()

            self.last_hypothesis = remaining_tokens
            tentative = "".join(t.word for t in remaining_tokens).strip()
            return emitted, tentative, infer_ms

    def finish(self) -> tuple[str, float]:
        with self._lock:
            audio_snap = self.audio_buffer.copy()
            offset_snap = self.buffer_time_offset
            last_committed_snap = self.last_committed_end
            committed_norms_snap = list(self.committed_norms)

        if len(audio_snap) < int(0.15 * SAMPLE_RATE):
            sista = self.punkter.slut()
            self.reset()
            return (sista + " " if sista else ""), 0.0

        final_words, infer_ms, efter = self._recognize_snapshot(
            audio_snap, offset_snap, last_committed_snap, committed_norms_snap
        )
        with self._lock:
            emitted = self._i_efterhand(efter)
            if final_words:
                emitted += self._format_emission(final_words)
            emitted += self.punkter.slut()
            if emitted and not emitted.endswith(" "):
                emitted += " "
        self.reset()
        return emitted, infer_ms
