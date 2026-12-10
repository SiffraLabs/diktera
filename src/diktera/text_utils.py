"""Shared text normalization, hallucination filtering, overlap stripping, and custom dictionary."""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from pathlib import Path

from .paths import get_replacements_path

SAMPLE_RATE = 16000

# Common Whisper / ASR silence hallucinations in Swedish & English
HALLUCINATION_PATTERNS = [
    re.compile(r"^\s*tack för att (du|ni) tittade[.!]*\s*$", re.IGNORECASE),
    re.compile(r"^\s*undertexter\b.*$", re.IGNORECASE),
    re.compile(r"^\s*textning[:\s].*$", re.IGNORECASE),
    re.compile(r"^\s*prenumerera\b.*$", re.IGNORECASE),
    re.compile(r"^\s*thank you for watching[.!]*\s*$", re.IGNORECASE),
    re.compile(r"^\s*[\.\,\!\?\-\s]+\s*$"),
]


@dataclass(frozen=True)
class WordToken:
    start: float
    end: float
    word: str

    @property
    def norm(self) -> str:
        return re.sub(r"[^\wåäöÅÄÖ]+", "", self.word).lower()


def is_hallucination(text: str) -> bool:
    stripped = text.strip()
    if not stripped:
        return True
    return any(p.match(stripped) for p in HALLUCINATION_PATTERNS)


def strip_committed_overlap(
    words: list[WordToken], committed_norms: list[str], max_overlap: int = 8
) -> list[WordToken]:
    """Remove any leading words that duplicate the tail of already-committed text."""
    if not words or not committed_norms:
        return words
    word_norms = [w.norm for w in words]
    max_k = min(max_overlap, len(committed_norms), len(word_norms))
    for k in range(max_k, 0, -1):
        if committed_norms[-k:] == word_norms[:k]:
            return words[k:]
    return words


def near_same_word(a: str, b: str) -> bool:
    """True if two normalized words are identical or near-duplicates (e.g. engelsk/engelska)."""
    if not a or not b:
        return False
    if a == b:
        return True
    shorter, longer = (a, b) if len(a) <= len(b) else (b, a)
    if len(shorter) >= 4 and longer.startswith(shorter) and (len(longer) - len(shorter)) <= 3:
        return True
    if len(shorter) >= 3 and longer.endswith(shorter) and len(longer) >= 5:
        return True
    return False


class ReplacementDictionary:
    """Hot-reloading word/phrase replacement dictionary backed by JSON."""

    def __init__(self, path: str | Path | None = None) -> None:
        self.path = get_replacements_path(path)
        self._mtime: float = -1.0
        self._rules: list[tuple[re.Pattern[str], str]] = []
        self.reload_if_changed()

    def reload_if_changed(self) -> None:
        mtime = self.path.stat().st_mtime if self.path.is_file() else 0.0
        if mtime == self._mtime:
            return
        self._mtime = mtime
        self._rules = self._load_rules()

    def _load_rules(self) -> list[tuple[re.Pattern[str], str]]:
        if not self.path.is_file():
            return []
        try:
            data = json.loads(self.path.read_text(encoding="utf-8"))
        except Exception:
            return []
        if not isinstance(data, dict):
            return []
        # Sort longest keys first so multi-word phrases match before single words
        items = sorted(
            ((str(k), str(v)) for k, v in data.items() if k),
            key=lambda kv: len(kv[0]),
            reverse=True,
        )
        return [
            (re.compile(rf"\b{re.escape(src)}\b", re.IGNORECASE), dst)
            for src, dst in items
        ]

    def apply(self, text: str) -> str:
        for pattern, replacement in self._rules:
            text = pattern.sub(replacement, text)
        return text
