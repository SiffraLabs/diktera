"""NYHETER.md: varje version har en kort mening, och den version som byggs finns med."""

import importlib.util
import re
import subprocess
import sys
from pathlib import Path

ROT = Path(__file__).resolve().parent.parent
_spec = importlib.util.spec_from_file_location("nyheter", ROT / ".github" / "nyheter.py")
nyheter = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(nyheter)


def _version() -> str:
    return re.search(r'^version = "([^"]+)"', (ROT / "pyproject.toml").read_text(encoding="utf-8"), re.M).group(1)


def test_versionen_som_byggs_har_en_mening():
    text = (ROT / "NYHETER.md").read_text(encoding="utf-8")
    assert nyheter.mening(text, _version()), f"{_version()} saknas i NYHETER.md"
    assert nyheter.versioner(text)[0][0] == _version(), "nyaste versionen står först"


def test_samma_version_overallt():
    v = _version()
    assert f"<Version>{v}</Version>" in (ROT / "windows/DikteraTray/DikteraTray.csproj").read_text(encoding="utf-8")
    assert f'#define MyAppVersion "{v}"' in (ROT / "windows/installer/Diktera.iss").read_text(encoding="utf-8")
    assert f'__version__ = "{v}"' in (ROT / "src/diktera/__init__.py").read_text(encoding="utf-8")


def test_meningarna_ar_korta():
    for v, m in nyheter.versioner((ROT / "NYHETER.md").read_text(encoding="utf-8")):
        assert m, f"{v} saknar text"
        assert len(m) <= nyheter.MAX_TECKEN, f"{v}: {len(m)} tecken, högst {nyheter.MAX_TECKEN}"
        assert m.endswith("."), f"{v}: en hel mening"


def test_tolkningen():
    text = "# Rubrik\n\nInledning.\n\n## 1.2.0\nNy sak,\npå två rader.\n\n## v1.1.0\nGammal sak.\n"
    assert nyheter.versioner(text) == [("1.2.0", "Ny sak, på två rader."), ("1.1.0", "Gammal sak.")]
    assert nyheter.mening(text, "v1.1.0") == "Gammal sak."
    assert nyheter.mening(text, "1.3.0") is None


def test_skriptet_skriver_releasens_text(tmp_path):
    skript = str(ROT / ".github" / "nyheter.py")
    fil = tmp_path / "nyheter.md"
    ok = subprocess.run([sys.executable, skript, "v" + _version(), str(fil)], capture_output=True)
    assert ok.returncode == 0
    text = (ROT / "NYHETER.md").read_text(encoding="utf-8")
    assert fil.read_text(encoding="utf-8") == nyheter.mening(text, _version()) + "\n"


def test_skriptet_stannar_utan_text(tmp_path):
    fil = tmp_path / "nyheter.md"
    fel = subprocess.run([sys.executable, str(ROT / ".github" / "nyheter.py"), "v99.0.0", str(fil)], capture_output=True)
    assert fel.returncode == 1 and not fil.exists()
