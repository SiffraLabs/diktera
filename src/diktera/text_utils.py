"""Shared text normalization, hallucination filtering, overlap stripping, and custom dictionary."""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from pathlib import Path

import numpy as np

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
    # När ljudet i ordet tar slut, om det är känt (Pianissimo: sista bokstavens tidsstämpel). Används för pausen
    # efter ordet; saknas det räknas från end.
    talslut: float | None = None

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


# ---------- Punkt bara vid längre pauser ----------
#
# Pianissimo sätter punkt där talet stannar upp en kort stund, också mitt i en mening ("dikterings. appen. som vi
# byggde"), och modellen har ingen inställning för det. Punkten efter ett ord hålls därför tillbaka tills nästa ord
# kommer: var tystnaden mellan dem minst MIN_PAUS sekunder står punkten kvar och nästa ord får stor bokstav, annars
# stryks den och ett vanligt ord efter den får liten bokstav (SMAORD, och de hela ord som finns i modellens ordlista).
# Sista punkten när knappen släpps står alltid kvar.

MIN_PAUS = 0.7  # s tystnad som räknas som en längre paus

# Ord som aldrig är namn och därför får liten bokstav när punkten före dem stryks ("appen. Som" blir "appen som").
# Andra ord behåller sin stora bokstav, så att namn som Hannes och Siffra står kvar.
SMAORD = frozenset(
    """och men så sen sedan det den de dem jag du vi ni han hon man att som är var blir har hade ska skulle kan kunde
    vill ville eller för om när då nu här där ja nej okej alltså typ kanske eh ehm öh mm liksom också även inte bara
    i på med till av från en ett vad hur varför vilken vilket vem precis absolut fast utan eftersom innan efter sin
    sitt sina min mitt mina din ditt dina vår vårt våra er ert era deras hans hennes dess något några någon ingen
    inget inga allt alla mer mest lite väldigt ganska jo ju nog väl""".split()
)


def _forsta_bokstav(text: str, stor: bool) -> str:
    for i, c in enumerate(text):
        if c.isalpha():
            return text[:i] + (c.upper() if stor else c.lower()) + text[i + 1 :]
    return text


def _karna(text: str) -> str:
    return text.strip().rstrip(".")


def tyst_paus(audio: np.ndarray, offset: float, fran: float, till: float, ruta: float = 0.02) -> float | None:
    """Längsta sammanhängande tystnaden (s) i ljudet mellan två tidpunkter (sekunder från inspelningens början).

    Tystnad är rutor om 20 ms vars ljudnivå ligger nära bruset i ljudet runt omkring. None när den delen av ljudet
    inte finns kvar."""
    n = int(ruta * SAMPLE_RATE)
    i0 = max(0, int(round((fran - offset) * SAMPLE_RATE)))
    i1 = min(len(audio), int(round((till - offset) * SAMPLE_RATE)))
    if i1 - i0 < n or len(audio) < 4 * n:
        return None
    hela = audio[: (len(audio) // n) * n].reshape(-1, n)
    niva = np.sqrt(np.mean(hela.astype(np.float64) ** 2, axis=1))
    brus, tal = float(np.percentile(niva, 10)), float(np.percentile(niva, 90))
    grans = min(max(3.0 * brus, 0.06 * tal, 0.002), 0.4 * tal) if tal > 0 else 0.002
    langst = kor = 0
    for i in range(i0, i1 - n + 1, n):
        rms = float(np.sqrt(np.mean(audio[i : i + n].astype(np.float64) ** 2)))
        kor = kor + 1 if rms < grans else 0
        langst = max(langst, kor)
    return langst * ruta


def vanliga_ord(vocab: Path) -> frozenset[str]:
    """Hela ord med liten bokstav i modellens ordlista (vocab.txt, "▁folk 1234"). Vanliga ord finns där som hela ord,
    namn bara i delar (Hannes, Sverige, Stockholm), så ett ord härifrån är inget namn och får liten bokstav när punkten
    före det stryks."""
    ut = set()
    try:
        rader = vocab.read_text(encoding="utf-8").splitlines()
    except OSError:
        return frozenset()
    for rad in rader:
        tok = rad.split(" ", 1)[0]
        if tok.startswith("▁") and len(tok) > 2 and tok[1:].isalpha() and tok[1:].islower():
            ut.add(tok[1:])
    return frozenset(ut)


class Punkter:
    """Håller tillbaka punkten efter ett ord tills pausen till nästa ord är känd (se MIN_PAUS)."""

    def __init__(self, min_paus: float = MIN_PAUS, vanliga: frozenset[str] = frozenset()) -> None:
        self.min_paus = min_paus
        self.vanliga = vanliga
        self.vantar = False

    def reset(self) -> None:
        self.vantar = False

    def ord(self, text: str, paus_fore: float | None) -> str:
        """Ordet som det ska skrivas. paus_fore är tystnaden före ordet; den behövs bara när vantar är sann."""
        fore = ""
        if self.vantar:
            if paus_fore is not None and paus_fore >= self.min_paus:
                fore = "."
                text = _forsta_bokstav(text, stor=True)
            elif self._inget_namn(_karna(text)):
                text = _forsta_bokstav(text, stor=False)
        karna = text.strip()
        # Bara en punkt efter ett vanligt ord: inte förkortningar (t.ex.), tal (3.) eller tre punkter
        self.vantar = karna.endswith(".") and not karna.endswith("..") and len(karna) >= 3 and karna[:-1].isalpha()
        if self.vantar:
            text = text.rstrip()[:-1]
        return fore + text

    def _inget_namn(self, karna: str) -> bool:
        """Ett småord, eller ett vanligt ord i modellens ordlista skrivet med bara första bokstaven stor (inte EU)."""
        lag = karna.lower()
        if lag in SMAORD:
            return True
        return lag in self.vanliga and karna[1:] == lag[1:]

    def slut(self) -> str:
        """Knappen är släppt: en punkt som hålls tillbaka skrivs ut."""
        ut = "." if self.vantar else ""
        self.vantar = False
        return ut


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
