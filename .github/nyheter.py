"""Texten om vad en version gör, ur NYHETER.md, för releasen på GitHub.

    python .github/nyheter.py v0.6.7 dist/nyheter.md

Skriver versionens mening i filen (UTF-8, så att å, ä och ö klarar sig i Windows), eller på skärmen utan fil. Saknas versionen i NYHETER.md slutar skriptet med en felkod, så att ingen release läggs
ut utan text. Samma fil ligger inbyggd i appen (Nyheter.cs), som visar de tre senaste under Om Diktera.
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

FIL = Path(__file__).resolve().parent.parent / "NYHETER.md"
MAX_TECKEN = 110  # två rader under Om Diktera, tre i rutan om en ny version


def versioner(text: str) -> list[tuple[str, str]]:
    """(version, mening) i filens ordning, nyaste först."""
    ut: list[tuple[str, str]] = []
    version: str | None = None
    rader: list[str] = []
    for rad in text.splitlines() + ["## slut"]:
        m = re.match(r"^##\s+v?(\S+)", rad)
        if m:
            if version is not None:
                ut.append((version, " ".join(rader).strip()))
            version = m.group(1) if m.group(1) != "slut" else None
            rader = []
        elif version is not None and rad.strip():
            rader.append(rad.strip())
    return ut


def mening(text: str, version: str) -> str | None:
    version = version.lstrip("vV")
    for v, m in versioner(text):
        if v == version:
            return m or None
    return None


def main(argv: list[str]) -> int:
    if len(argv) not in (2, 3):
        print("Användning: nyheter.py <version eller tagg> [fil]", file=sys.stderr)
        return 2
    m = mening(FIL.read_text(encoding="utf-8"), argv[1])
    if m is None:
        print(f"{argv[1]} saknas i NYHETER.md: skriv vad versionen gör innan den läggs ut.", file=sys.stderr)
        return 1
    if len(argv) == 3:
        Path(argv[2]).write_text(m + "\n", encoding="utf-8")
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stdout.write(m + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
