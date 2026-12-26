"""Regras de pronúncia PT-BR aplicadas aos sons (fonemas IPA do espeak-ng) antes do modelo.

Cada regra recebe e devolve a lista de sons de uma frase. Elas corrigem traços que o espeak-ng
gera fora do padrão brasileiro ou que o Cadu articula mal. Usam só sons que o Cadu viu bastante
no treino (contagem do .onnx.json), para a voz não quebrar.
"""

from __future__ import annotations

from collections.abc import Callable

VOWELS = set("aeiouɐɛɔɪʊə")
NASAL_MARK = "\u0303"
STRESS = {"ˈ", "ˌ"}
GLIDES = {"j", "w"}
FRICATIVES = set("fvszʃʒ")


def _next_sound(ph: list[str], i: int, skip_space: bool = True) -> str:
    j = i + 1
    while j < len(ph) and (ph[j] in STRESS or (skip_space and ph[j] == " ")):
        j += 1
    return ph[j] if j < len(ph) else ""


def _coda(ph: list[str], i: int) -> bool:
    """O som i fecha a sílaba: depois dele (pulando acento) não vem vogal na mesma palavra."""
    j = i + 1
    while j < len(ph) and ph[j] in STRESS:
        j += 1
    # semivogal (j, w) depois do R também abre sílaba: "cartório" (ɾj), "dinheiro outra" (ɾw)
    return not (j < len(ph) and ph[j][:1] in VOWELS | GLIDES)


def r_coda_forte(ph: list[str]) -> list[str]:
    """R fraco (ɾ) no fim da sílaba vira R forte de garganta (x), como no Rio e em SP: 'artigo', 'porta'."""
    return ["x" if p == "ɾ" and _coda(ph, i) else p for i, p in enumerate(ph)]


def nasal_sem_n(ph: list[str]) -> list[str]:
    """Tira o N inteiro que o espeak-ng põe entre vogal nasal e F/V/S/Z/CH/J ('ĩnf' -> 'ĩf').

    No português brasileiro a vogal já é nasal; o N audível nesses casos soa estrangeiro.
    """
    out: list[str] = []
    for i, p in enumerate(ph):
        prev = out[-1] if out else ""
        if p == "n" and prev == NASAL_MARK and (ph[i + 1] if i + 1 < len(ph) else "") in FRICATIVES:
            continue
        out.append(p)
    return out


def lh_lj(ph: list[str]) -> list[str]:
    """LH (ʎ) vira 'lj', realização comum no Brasil, com sons que o Cadu treinou bem."""
    out: list[str] = []
    for p in ph:
        out.extend(["l", "j"] if p == "ʎ" else [p])
    return out


def tonica_longa(ph: list[str]) -> list[str]:
    """Segura a vogal forte antes de R de fim de sílaba ou de LH: 'vírgula', 'norma', 'escolha'.

    O Cadu engole essas vogais; com a duração marcada (ː) o R e o LH saem inteiros.
    """
    out: list[str] = []
    for i, p in enumerate(ph):
        out.append(p)
        prox = ph[i + 1] if i + 1 < len(ph) else ""
        if i and ph[i - 1] == "ˈ" and p in VOWELS and (
                prox == "ʎ" or (prox in ("ɾ", "x") and _coda(ph, i + 1)) or ph[i + 1:i + 3] == ["l", "j"]):
            out.append("ː")
    return out


RULES: dict[str, Callable[[list[str]], list[str]]] = {
    "r_coda_forte": r_coda_forte,
    "nasal_sem_n": nasal_sem_n,
    "lh_lj": lh_lj,
    "tonica_longa": tonica_longa,
}


def apply(ph: list[str], names: list[str]) -> list[str]:
    for name in names:
        ph = RULES[name](ph)
    return ph
