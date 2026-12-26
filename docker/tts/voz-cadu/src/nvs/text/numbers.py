"""Números por extenso em português brasileiro."""

from __future__ import annotations

UNITS_M = ["zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez",
           "onze", "doze", "treze", "quatorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove"]
TENS = ["", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa"]
HUNDREDS_M = ["", "cento", "duzentos", "trezentos", "quatrocentos", "quinhentos", "seiscentos",
              "setecentos", "oitocentos", "novecentos"]
SCALES = [("", ""), ("mil", "mil"), ("milhão", "milhões"), ("bilhão", "bilhões"), ("trilhão", "trilhões")]

ORD_UNITS = ["", "primeiro", "segundo", "terceiro", "quarto", "quinto", "sexto", "sétimo", "oitavo", "nono"]
ORD_TENS = ["", "décimo", "vigésimo", "trigésimo", "quadragésimo", "quinquagésimo", "sexagésimo",
            "septuagésimo", "octogésimo", "nonagésimo"]
ORD_HUNDREDS = ["", "centésimo", "ducentésimo", "trecentésimo", "quadringentésimo", "quingentésimo",
                "sexcentésimo", "septingentésimo", "octingentésimo", "noningentésimo"]


def _feminine(word: str) -> str:
    if word == "um":
        return "uma"
    if word == "dois":
        return "duas"
    if word.endswith("entos"):
        return word[:-5] + "entas"
    return word


def _below_thousand(n: int, feminine: bool) -> str:
    if n == 100:
        return "cem"
    parts = []
    h, rest = divmod(n, 100)
    if h:
        parts.append(HUNDREDS_M[h])
    if rest:
        if rest < 20:
            parts.append(UNITS_M[rest])
        else:
            t, u = divmod(rest, 10)
            parts.append(TENS[t] + (f" e {UNITS_M[u]}" if u else ""))
    words = " e ".join(parts)
    if feminine:
        words = " ".join(_feminine(w) for w in words.split(" "))
    return words


def cardinal(n: int, feminine: bool = False) -> str:
    if n < 0:
        return "menos " + cardinal(-n, feminine)
    if n == 0:
        return "zero"
    if n >= 10**15:  # sem nome usual: lido dígito a dígito, com pausa a cada quatro
        d = str(n)
        return ", ".join(digits(d[i:i + 4]) for i in range(0, len(d), 4))
    groups = []
    while n:
        n, g = divmod(n, 1000)
        groups.append(g)
    chunks: list[tuple[int, str]] = []
    for idx in range(len(groups) - 1, -1, -1):
        g = groups[idx]
        if not g:
            continue
        singular, plural = SCALES[idx]
        if idx == 1 and g == 1:
            text = "mil"
        else:
            # milhão/bilhão são masculinos; o gênero só vale para centenas e milhares
            text = _below_thousand(g, feminine and idx <= 1)
            if idx == 1:
                text += " mil"
            elif idx > 1:
                text += " " + (singular if g == 1 else plural)
        chunks.append((g, text))
    out = chunks[0][1]
    for i, (g, text) in enumerate(chunks[1:], start=1):
        # "e" antes do último grupo quando ele é < 100 ou centena redonda
        last = i == len(chunks) - 1
        if last and (g < 100 or g % 100 == 0):
            out += " e " + text
        else:
            out += " " + text
    return out


def ordinal(n: int, feminine: bool = False) -> str:
    if n <= 0 or n >= 1000:
        return cardinal(n, feminine)
    h, rest = divmod(n, 100)
    t, u = divmod(rest, 10)
    parts = [p for p in (ORD_HUNDREDS[h], ORD_TENS[t], ORD_UNITS[u]) if p]
    if feminine:
        parts = [p[:-1] + "a" for p in parts]
    return " ".join(parts)


def decimal(int_part: str, frac_part: str, feminine: bool = False) -> str:
    """'18', '7' -> 'dezoito vírgula sete'; zeros à esquerda são lidos um a um."""
    words = cardinal(int(int_part), feminine) + " vírgula "
    lead = len(frac_part) - len(frac_part.lstrip("0"))
    rest = frac_part[lead:]
    words += " ".join(["zero"] * lead)
    if rest:
        words += (" " if lead else "") + cardinal(int(rest), feminine)
    return words


def digits(s: str) -> str:
    return " ".join(UNITS_M[int(c)] for c in s if c.isdigit())
