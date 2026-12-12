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
