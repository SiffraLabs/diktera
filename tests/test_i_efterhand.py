"""Tecken som modellen sätter på ett ord först efter att det skrivits: frågetecken och punkt efter en paus."""

from __future__ import annotations

from types import SimpleNamespace

import numpy as np

from diktera.pianissimo import PianissimoStreamingTranscriber
from diktera.text_utils import MIN_PAUS, SAMPLE_RATE, WordToken


class Modell:
    """Låtsasmodell: svarar med de ord och tider den fått, ett ord per token."""

    def __init__(self) -> None:
        self.svar: list[tuple[str, float]] = []

    def recognize(self, audio, sample_rate):
        return SimpleNamespace(tokens=[o for o, _ in self.svar], timestamps=[t for _, t in self.svar])


def streamer(tmp_path) -> tuple[PianissimoStreamingTranscriber, Modell]:
    m = Modell()
    s = PianissimoStreamingTranscriber(m, replacements_path=tmp_path / "tom.json")
    return s, m


def skrivet(s: PianissimoStreamingTranscriber, *ord_: str) -> None:
    """Som om orden redan skrivits ut utan tecken."""
    for i, o in enumerate(ord_):
        s.committed_norms.append(WordToken(0, 0, o).norm)
        s.forra_ord = WordToken(start=i * 0.3, end=i * 0.3 + 0.25, word=o, talslut=i * 0.3 + 0.2)
    s.has_emitted_any = True
    s.last_committed_end = len(ord_) * 0.3 - 0.05


def test_fragetecken_pa_skrivet_ord_skrivs_fore_nasta_ord(tmp_path) -> None:
    s, m = streamer(tmp_path)
    skrivet(s, " hur", " mår", " du")
    m.svar = [(" hur", 0.0), (" mår", 0.3), (" du", 0.6), ("?", 0.75), (" Jag", 1.4)]
    ord_, _, efter = s._recognize_snapshot(np.full(2 * SAMPLE_RATE, 0.1, np.float32), 0.0, s.last_committed_end,
                                           s.committed_norms)
    assert [w.word for w in ord_] == [" Jag"]
    assert efter == "?"
    assert s._i_efterhand(efter) == "?"
    assert s._i_efterhand("?") == ""  # bara en gång


def test_punkt_i_efterhand_ger_liten_bokstav_pa_smaord_efter_kort_paus(tmp_path) -> None:
    s, _ = streamer(tmp_path)
    skrivet(s, " och", " sen", " typ")
    assert s._i_efterhand(".") == ""
    assert s.punkter.vantar
    s.audio_buffer = np.full(2 * SAMPLE_RATE, 0.1, np.float32)  # inget tyst i ljudet: kort paus
    assert s._med_punkter([WordToken(0.95, 1.2, " Och")]) == " och"


def test_punkt_i_efterhand_star_kvar_vid_lang_paus(tmp_path) -> None:
    s, _ = streamer(tmp_path)
    skrivet(s, " det", " funkar")
    s._i_efterhand(".")
    ljud = np.full(3 * SAMPLE_RATE, 0.1, np.float32)
    ljud[int(0.6 * SAMPLE_RATE) : int((0.6 + MIN_PAUS + 0.3) * SAMPLE_RATE)] = 0.0
    s.audio_buffer = ljud
    assert s._med_punkter([WordToken(0.6 + MIN_PAUS + 0.1, 2.0, " Jag")]) == ". Jag"


def test_inget_tecken_nar_ordet_redan_har_ett(tmp_path) -> None:
    s, _ = streamer(tmp_path)
    skrivet(s, " vad", " tycker", " du?")
    assert s._i_efterhand("?") == ""
    assert s._i_efterhand(".") == ""
    assert not s.punkter.vantar


def test_annat_ord_fore_ger_inget_tecken(tmp_path) -> None:
    s, m = streamer(tmp_path)
    skrivet(s, " hur", " mår", " du")
    m.svar = [(" en", 0.0), (" annan", 0.3), (" sak", 0.6), ("?", 0.75), (" Jag", 1.4)]
    _, _, efter = s._recognize_snapshot(np.full(2 * SAMPLE_RATE, 0.1, np.float32), 0.0, s.last_committed_end,
                                        s.committed_norms)
    assert efter == ""
