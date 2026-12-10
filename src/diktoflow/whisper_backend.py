"""Optional KB-Whisper streaming backend (requires `diktoflow[gpu]` / faster-whisper)."""

from __future__ import annotations

import threading
import time
from pathlib import Path

import numpy as np

from .text_utils import (
    SAMPLE_RATE,
    ReplacementDictionary,
    WordToken,
    is_hallucination,
    strip_committed_overlap,
)

DEFAULT_WHISPER_MODEL = "PierreMesure/kb-whisper-medium-ct2"


def load_whisper_model(
    model_id: str = DEFAULT_WHISPER_MODEL,
    device: str = "cuda",
    compute_type: str = "int8_float16",
    language: str = "sv",
):
    """Load and warm up a faster-whisper / KB-Whisper model."""
    try:
        from faster_whisper import WhisperModel
    except ImportError as exc:
        raise RuntimeError(
            "Whisper-backend kräver extra GPU-beroenden. Installera med: pip install 'diktoflow[gpu]'"
        ) from exc

    model = WhisperModel(model_id, device=device, compute_type=compute_type)
    dummy = np.zeros(int(0.5 * SAMPLE_RATE), dtype=np.float32)
    segments, _ = model.transcribe(dummy, language=language, beam_size=1, vad_filter=False)
    list(segments)
    return model


class WhisperStreamingTranscriber:
    """Incrementally transcribes a live 16 kHz mono float32 stream using LocalAgreement-2."""

    def __init__(
        self,
        model,
        language: str = "sv",
        min_chunk_seconds: float = 0.30,
        edge_margin_seconds: float = 0.15,
        force_commit_age_seconds: float = 1.1,
        max_buffer_seconds: float = 6.0,
        rms_threshold: float = 0.003,
        initial_prompt: str = "",
        replacements_path: str | Path | None = None,
    ) -> None:
        self.model = model
        self.language = language
        self.min_chunk_seconds = min_chunk_seconds
        self.edge_margin_seconds = edge_margin_seconds
        self.force_commit_age_seconds = force_commit_age_seconds
        self.max_buffer_seconds = max_buffer_seconds
        self.rms_threshold = rms_threshold
        self.base_prompt = initial_prompt
        self.dictionary = ReplacementDictionary(replacements_path)
        self._lock = threading.Lock()
        self.reset()

    def reset(self) -> None:
        self.dictionary.reload_if_changed()
        with self._lock:
            self.audio_buffer = np.zeros(0, dtype=np.float32)
            self.buffer_time_offset: float = 0.0
            self.last_committed_end: float = 0.0
            self.last_hypothesis: list[WordToken] = []
            self.committed_text_parts: list[str] = []
            self.committed_norms: list[str] = []
            self.has_emitted_any: bool = False
            self.samples_since_last_infer: int = 0

    def feed_pcm16(self, pcm_bytes: bytes) -> None:
        if not pcm_bytes:
            return
        samples = np.frombuffer(pcm_bytes, dtype=np.int16).astype(np.float32) / 32768.0
        with self._lock:
            self.audio_buffer = np.concatenate((self.audio_buffer, samples))
            self.samples_since_last_infer += len(samples)

    def _build_prompt(self) -> str | None:
        committed = "".join(self.committed_text_parts).strip()
        tail = committed[-220:] if committed else ""
        if self.base_prompt and tail:
            return f"{self.base_prompt} {tail}"
        return tail or self.base_prompt or None

    def _transcribe_snapshot(
        self,
        audio: np.ndarray,
        offset: float,
        last_committed_end: float,
        committed_norms: list[str],
        prompt: str | None,
        beam_size: int = 1,
    ) -> tuple[list[WordToken], float]:
        t0 = time.perf_counter()
        if len(audio) < int(0.15 * SAMPLE_RATE):
            return [], 0.0

        rms = float(np.sqrt(np.mean(audio**2)))
        if rms < self.rms_threshold:
            return [], 0.0

        segments, _info = self.model.transcribe(
            audio,
            language=self.language,
            beam_size=beam_size,
            word_timestamps=True,
            vad_filter=False,
            condition_on_previous_text=False,
            initial_prompt=prompt,
            temperature=0.0,
            no_speech_threshold=0.6,
        )

        words: list[WordToken] = []
        for seg in segments:
            if not seg.words:
                continue
            for w in seg.words:
                abs_start = offset + float(w.start)
                abs_end = offset + float(w.end)
                if abs_end <= last_committed_end - 0.08:
                    continue
                words.append(WordToken(start=abs_start, end=abs_end, word=w.word))

        words = strip_committed_overlap(words, committed_norms)
        while words and ((words[0].start + words[0].end) * 0.5) < last_committed_end - 0.12:
            words.pop(0)

        elapsed_ms = (time.perf_counter() - t0) * 1000.0
        return words, elapsed_ms

    def _format_emission(self, tokens: list[WordToken]) -> str:
        raw = "".join(t.word for t in tokens)
        if is_hallucination(raw):
            return ""
        raw = self.dictionary.apply(raw)
        if not self.has_emitted_any:
            raw = raw.lstrip()
        else:
            if raw and not raw[0].isspace() and raw[0] not in ".,!?;:)":
                raw = " " + raw
        if raw:
            self.has_emitted_any = True
            self.committed_text_parts.append(raw)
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
            prompt_snap = self._build_prompt()

        audio_end = offset_snap + (len(audio_snap) / SAMPLE_RATE)
        current_words, infer_ms = self._transcribe_snapshot(
            audio_snap, offset_snap, last_committed_snap, committed_norms_snap, prompt_snap
        )

        with self._lock:
            if not current_words:
                self.last_hypothesis = []
                return "", "", infer_ms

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

            emitted = ""
            if committed_tokens:
                self.last_committed_end = committed_tokens[-1].end
                emitted = self._format_emission(committed_tokens)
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
            prompt_snap = self._build_prompt()

        if len(audio_snap) < int(0.15 * SAMPLE_RATE):
            self.reset()
            return "", 0.0

        final_words, infer_ms = self._transcribe_snapshot(
            audio_snap, offset_snap, last_committed_snap, committed_norms_snap, prompt_snap
        )
        with self._lock:
            emitted = ""
            if final_words:
                emitted = self._format_emission(final_words)
                if emitted and not emitted.endswith(" "):
                    emitted += " "
        self.reset()
        return emitted, infer_ms
