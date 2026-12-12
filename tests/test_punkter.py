"""Punkt bara vid längre pauser."""

from __future__ import annotations

import numpy as np

from diktera.text_utils import MIN_PAUS, SAMPLE_RATE, Punkter, tyst_paus, vanliga_ord


def skriv(ord_och_pauser: list[tuple[str, float | None]]) -> str:
    p = Punkter()
    ut = "".join(p.ord(o, paus) for o, paus in ord_och_pauser)
    return ut + p.slut()


def test_kort_paus_stryker_punkten_och_smaordet_far_liten_bokstav() -> None:
    assert skriv([("Skitbra", None), (" jobb", 0.1), (" på", 0.1), (" dikterings.", 0.1), (" Appen", 0.3)]) == (
        "Skitbra jobb på dikterings Appen"
    )
    assert skriv([("Låter", None), (" bra.", 0.1), (" Som", 0.2), (" vi", 0.1)]) == "Låter bra som vi"


def test_lang_paus_behaller_punkten_och_ger_stor_bokstav() -> None:
    assert skriv([("Det", None), (" funkar.", 0.1), (" jag", MIN_PAUS + 0.1), (" tycker", 0.1)]) == (
        "Det funkar. Jag tycker"
    )


def test_namn_behaller_stor_bokstav_nar_punkten_stryks() -> None:
    assert skriv([("Ring", None), (" Cornelia.", 0.1), (" Hannes", 0.2), (" vet", 0.1)]) == "Ring Cornelia Hannes vet"


def test_sista_punkten_star_kvar_nar_knappen_slapps() -> None:
    assert skriv([("Det", None), (" är", 0.1), (" klart.", 0.1)]) == "Det är klart."


def test_forkortningar_tal_och_fragetecken_rors_inte() -> None:
    assert skriv([("Till", None), (" t.ex.", 0.1), (" kommunen", 0.1)]) == "Till t.ex. kommunen"
    assert skriv([("Kapitel", None), (" 3.", 0.1), (" handlar", 0.1)]) == "Kapitel 3. handlar"
    assert skriv([("Eller", None), (" vad", 0.1), (" tycker", 0.1), (" du?", 0.1), (" Man", 0.1)]) == (
        "Eller vad tycker du? Man"
    )


def test_okand_paus_stryker_punkten() -> None:
    assert skriv([("Okej.", None), (" jag", None)]) == "Okej jag"


def _ljud(delar: list[tuple[str, float]]) -> np.ndarray:
    rng = np.random.default_rng(1)
    ut = []
    for typ, s in delar:
        n = int(s * SAMPLE_RATE)
        t = np.arange(n) / SAMPLE_RATE
        if typ == "tal":
            ut.append(0.2 * np.sin(2 * np.pi * 220 * t) * (0.6 + 0.4 * np.sin(2 * np.pi * 3 * t)))
        else:
            ut.append(0.002 * rng.standard_normal(n))
    return np.concatenate(ut).astype(np.float32)


def test_tyst_paus_mater_tystnaden_mellan_orden() -> None:
    ljud = _ljud([("tal", 1.0), ("tyst", 0.9), ("tal", 1.0), ("tyst", 0.25), ("tal", 1.0)])
    lang = tyst_paus(ljud, 0.0, 0.9, 2.1)
    kort = tyst_paus(ljud, 0.0, 2.8, 3.4)
    assert lang is not None and 0.8 <= lang <= 0.95
    assert kort is not None and kort < 0.3


def test_tyst_paus_med_offset_och_ljud_som_saknas() -> None:
    ljud = _ljud([("tal", 1.0), ("tyst", 0.8), ("tal", 1.0)])
    assert abs(tyst_paus(ljud, 10.0, 10.9, 11.9) - 0.8) <= 0.06
    assert tyst_paus(ljud, 10.0, 2.0, 3.0) is None


def test_vanligt_ord_ur_modellens_ordlista_far_liten_bokstav_men_inte_namn_och_forkortningar() -> None:
    p = Punkter(vanliga=frozenset({"folk", "två", "eu"}))
    ut = "".join(p.ord(o, 0.1) for o in ["någonting.", " Folk", " är.", " Hannes", " vet.", " EU", " två."]) + p.slut()
    assert ut == "någonting folk är Hannes vet EU två."


def test_vanliga_ord_lases_ur_ordlistan(tmp_path) -> None:
    vocab = tmp_path / "vocab.txt"
    vocab.write_text("<unk> 0\n▁folk 1\n▁Vi 2\n▁två 3\n▁s 4\nen 5\n▁e-post 6\n", encoding="utf-8")
    assert vanliga_ord(vocab) == frozenset({"folk", "två"})
    assert vanliga_ord(tmp_path / "saknas.txt") == frozenset()
