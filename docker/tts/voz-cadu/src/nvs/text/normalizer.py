"""Normalizador PT-BR: escreve por extenso o que o fonetizador lê mal.

Regra de ouro: muda só a forma de falar, nunca o significado. O que não
reconhecer com segurança fica como está.
"""

from __future__ import annotations

import re
from pathlib import Path

from nvs.text.numbers import cardinal, decimal, digits, ordinal

LETTERS = {
    "A": "a", "B": "bê", "C": "cê", "D": "dê", "E": "é", "F": "éfe", "G": "gê", "H": "agá", "I": "i",
    "J": "jota", "K": "cá", "L": "éle", "M": "ême", "N": "êne", "O": "ó", "P": "pê", "Q": "quê",
    "R": "érre", "S": "ésse", "T": "tê", "U": "u", "V": "vê", "W": "dáblio", "X": "xis", "Y": "ípsilon",
    "Z": "zê",
}
# Siglas lidas como palavra. As demais (2 a 5 maiúsculas) são soletradas.
ACRONYMS_AS_WORD = {
    "ONU": "onu", "CEP": "cep", "PIS": "pis", "OAB": "oabê", "DETRAN": "detran", "INMETRO": "inmetro",
    "SUS": "sus", "FIES": "fies", "ENEM": "enem", "PROCON": "procon", "IPCA": "ipêcêá", "SELIC": "selic",
    "EBITDA": "ebítida", "NASA": "nasa", "UNESCO": "unesco", "FIFA": "fifa", "PIB": "pib",
    "ISO": "iso",
}
KEEP_AS_IS = {"I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"}  # tratados como romanos

MONTHS = ["", "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto",
          "setembro", "outubro", "novembro", "dezembro"]

UNITS = {
    "kWh": ("quilowatt-hora", "quilowatts-hora"), "km²": ("quilômetro quadrado", "quilômetros quadrados"),
    "m²": ("metro quadrado", "metros quadrados"), "m³": ("metro cúbico", "metros cúbicos"),
    "km": ("quilômetro", "quilômetros"), "cm": ("centímetro", "centímetros"), "mm": ("milímetro", "milímetros"),
    "kg": ("quilo", "quilos"), "mg": ("miligrama", "miligramas"), "ml": ("mililitro", "mililitros"),
    "km/h": ("quilômetro por hora", "quilômetros por hora"), "m/s": ("metro por segundo", "metros por segundo"),
    "°C": ("grau Celsius", "graus Celsius"), "°": ("grau", "graus"), "MB": ("megabyte", "megabytes"), "GB": ("gigabyte", "gigabytes"),
    "TB": ("terabyte", "terabytes"), "KB": ("quilobyte", "quilobytes"), "ms": ("milissegundo", "milissegundos"),
    "mol/L": ("mol por litro", "mols por litro"), "m": ("metro", "metros"), "g": ("grama", "gramas"), "L": ("litro", "litros"), "ha": ("hectare", "hectares"), "h": ("hora", "horas"),
}
SCALE_WORDS = {"mil": "mil", "milhão": "milhão", "milhões": "milhões", "bilhão": "bilhão", "bilhões": "bilhões",
               "mi": "milhões", "bi": "bilhões", "tri": "trilhões", "trilhão": "trilhão", "trilhões": "trilhões"}

ROMAN = {"I": 1, "V": 5, "X": 10, "L": 50, "C": 100, "D": 500, "M": 1000}

NUM = r"\d{1,3}(?:\.\d{3})+|\d+"


def _to_int(s: str) -> int:
    return int(s.replace(".", ""))


def _roman_to_int(s: str) -> int | None:
    total, prev = 0, 0
    for ch in reversed(s):
        v = ROMAN.get(ch)
        if v is None:
            return None
        total += -v if v < prev else v
        prev = max(prev, v)
    return total or None


def _digit_groups(s: str) -> str:
    """Código longo lido dígito a dígito, com uma pausa a cada quatro."""
    d = re.sub(r"\D", "", s)
    return ", ".join(digits(d[i:i + 4]) for i in range(0, len(d), 4))


def _is_code(int_s: str) -> bool:
    """Protocolo, chave de nota, código de barras: não é quantidade."""
    if "." in int_s:
        return len(int_s.replace(".", "")) > 15
    return len(int_s) > 12 or (len(int_s) >= 5 and int_s[0] == "0")


def _number(int_s: str, frac_s: str | None, feminine: bool = False) -> str:
    if _is_code(int_s):
        return _digit_groups(int_s) + (f" vírgula {digits(frac_s)}" if frac_s else "")
    if frac_s:
        return decimal(str(_to_int(int_s)), frac_s, feminine)
    return cardinal(_to_int(int_s), feminine)


def _money(m: re.Match) -> str:
    symbol, int_s, frac_s, scale = m.group("sym"), m.group("int"), m.group("frac"), m.group("scale")
    unit = {"R$": ("real", "reais"), "US$": ("dólar", "dólares"), "€": ("euro", "euros"),
            "U$": ("dólar", "dólares")}[symbol]
    if scale:
        scale_word = SCALE_WORDS[scale.lower()]
        value = _number(int_s, frac_s)
        return f"{value} {scale_word} {unit[1]}" if scale_word == "mil" else f"{value} {scale_word} de {unit[1]}"
    if _is_code(int_s):
        return f"{_number(int_s, frac_s)} {unit[1]}"
    if frac_s and len(frac_s) > 2:  # tarifa: "R$ 0,385 por kWh"
        return f"{_number(int_s, frac_s)} {unit[1]}"
    n = _to_int(int_s)
    cents = int((frac_s or "0").ljust(2, "0")[:2])
    words = f"{cardinal(n)} {unit[0] if n == 1 else unit[1]}" if n else ""
    if n and n % 1_000_000 == 0:
        words = f"{cardinal(n)} de {unit[1]}"
    if cents:
        c = f"{cardinal(cents)} {'centavo' if cents == 1 else 'centavos'}"
        words = f"{words} e {c}" if words else c
    return words or f"zero {unit[1]}"


def _percent(m: re.Match) -> str:
    return f"{_number(m.group('int'), m.group('frac'))} por cento"


DATE_BEFORE = re.compile(r"(?:\b(?:em|dia|dias|até|desde|no|a partir de|entre|vencimento|data)|[:(])\s*$", re.IGNORECASE)
RANGE_AFTER = re.compile(r"\s(?:a|à|até)\s\d{1,2}/\d{1,2}\b")  # "de 1/3 a 15/3"
DATE_RANGE_BEFORE = re.compile(r"\bde \d{1,2}/\d{1,2} (?:a|à|até)\s*$")
FRACTION_OF = re.compile(r"\s(?:d[oae]s?|avos)\b(?!\s\d{4}\b)", re.IGNORECASE)


# Contexto que decide se "1/3 a 2/3" são frações ou dias do ano; vale a palavra mais perto.
FRACTION_CONTEXT = re.compile(r"\b(?:aument|redu[zç]|diminu|acr[eé]sc|majora|minora|pena|desconto|fraç|quinhão|quot|cota|parte)\w*",
                              re.IGNORECASE)
DATE_CONTEXT = re.compile(r"\b(?:inscri|férias|períod|prazo|viagem|vigência|evento|recesso|funciona|abert|realiza|ocorr|"
                          r"acontec|dias?\b|datas?\b|vencimento|plantão|estadia|hosped|licença|feira|semana)\w*", re.IGNORECASE)


def _date_pair(m: re.Match) -> str:
    """"de 1/3 a 2/3", "entre 1/6 e 1/2": as duas têm de sair do mesmo jeito."""
    partes = [(int(m.group("a1")), int(m.group("b1"))), (int(m.group("a2")), int(m.group("b2")))]
    zeros = any(m.group(k)[0] == "0" for k in ("a1", "b1", "a2", "b2"))
    fracao = not zeros and all(a < b and b >= 2 for a, b in partes)
    if fracao and not FRACTION_OF.match(m.string, m.end()):
        antes = m.string[max(0, m.start() - 80):m.start()].rsplit("\n", 1)[-1]
        f = max((x.start() for x in FRACTION_CONTEXT.finditer(antes)), default=-1)
        d = max((x.start() for x in DATE_CONTEXT.finditer(antes)), default=-1)
        fracao = f >= d if max(f, d) >= 0 else m.group("pre").lower().strip() in ("", "de")
    if not fracao and not all(1 <= a <= 31 and 1 <= b <= 12 for a, b in partes):
        return m.group(0)
    if fracao:
        x, y = (_fraction_words(a, b) for a, b in partes)
    else:
        x, y = (f"{'primeiro' if a == 1 else cardinal(a)} de {MONTHS[b]}" for a, b in partes)
    return f"{m.group('pre')}{x} {m.group('lig')} {y}"


def _is_fraction(m: re.Match) -> bool:
    """"3/4 da dívida" é fração; "até 30/11" e "01/03" são datas. Ano escrito é sempre data."""
    a, b = m.group("d"), m.group("m")
    if m.group("y") or a[0] == "0" or b[0] == "0" or int(a) >= int(b) or int(b) < 2:
        return False
    if FRACTION_OF.match(m.string, m.end()):
        return True
    if int(b) > 12:  # "23/25" solto costuma ser numeração, não fração
        return False
    before = m.string[max(0, m.start() - 24):m.start()]
    if re.search(r"\b(?:vencimento|reunião|sessão|audiência|assembleia|ata|e-mail|decisão|sentença|despacho) de\s*$",
                 before, re.IGNORECASE):
        return False
    if re.search(r"\bde\s*$", before) and RANGE_AFTER.match(m.string, m.end()):
        return False
    return not (DATE_BEFORE.search(before) or DATE_RANGE_BEFORE.search(before))


def _fraction(m: re.Match) -> str:
    a, b = int(m.group("d")), int(m.group("m"))
    if (a, b) == (1, 2) and re.match(r"\sd[oa]s?\b", m.string[m.end():]):
        return "metade"
    words = _fraction_words(a, b)
    return words.removesuffix(" avos") if re.match(r"\savos\b", m.string[m.end():]) else words


def _fraction_words(a: int, b: int) -> str:
    if b <= 10:
        name = {2: "meio", 3: "terço"}.get(b) or ordinal(b)
        return f"{cardinal(a)} {name}{'s' if a > 1 else ''}"
    return f"{cardinal(a)} {cardinal(b)} avos"


def _date(m: re.Match) -> str:
    if _is_fraction(m):
        return _fraction(m)
    d, mo, y = int(m.group("d")), int(m.group("m")), m.group("y")
    if not (1 <= d <= 31 and 1 <= mo <= 12):
        return m.group(0)
    day = "primeiro" if d == 1 else cardinal(d)
    out = f"{day} de {MONTHS[mo]}"
    if y:
        year = int(y) if len(y) == 4 else 2000 + int(y)
        out += f" de {cardinal(year)}"
    return out


def _time(m: re.Match) -> str:
    h, mi = int(m.group("h")), int(m.group("mi") or 0)
    if mi > 59 or h > 24:
        return m.group(0)
    out = f"{cardinal(h, feminine=True)} {'hora' if h == 1 else 'horas'}"
    if mi:
        out += f" e {cardinal(mi)} {'minuto' if mi == 1 else 'minutos'}"
    return out


def _legal(m: re.Match) -> str:
    kind, num, mark = m.group("kind"), m.group("num"), m.group("mark")
    name = {"art": "artigo", "arts": "artigos", "§": "parágrafo", "§§": "parágrafos"}[kind.lower().rstrip(".")]
    n = _to_int(num)
    # Convenção jurídica: ordinal até o nono, cardinal do décimo em diante.
    spoken = ordinal(n) if n <= 9 else cardinal(n)
    return f"{name} {spoken}" + ("" if mark is None else "")


def _inciso(m: re.Match) -> str:
    n = _roman_to_int(m.group("roman"))
    return m.group(0) if n is None else f"{m.group('word')} {cardinal(n)}"


def _clausula(m: re.Match) -> str:
    n = _roman_to_int(m.group("roman"))
    if n is None:
        return m.group(0)
    return f"{m.group('word')} {ordinal(n, feminine=True) if n <= 10 else cardinal(n)}"


def _item_romano(m: re.Match) -> str:
    n = _roman_to_int((m.group("r") or m.group("r2")).upper())
    return m.group(0) if n is None else f"{cardinal(n)}, "


def _ordinal(m: re.Match) -> str:
    n = _to_int(m.group("num"))
    return ordinal(n, feminine=m.group("mark") in ("ª", "a"))


def _unit(m: re.Match) -> str:
    value = _number(m.group("int"), m.group("frac"), feminine=m.group("unit") == "h")
    singular, plural = UNITS[m.group("unit")]
    one = not m.group("frac") and _to_int(m.group("int")) == 1
    return f"{value} {singular if one else plural}"


def _acronym(m: re.Match) -> str:
    word = m.group(0)
    if word in KEEP_AS_IS:
        return word
    if word in ACRONYMS_AS_WORD:
        return ACRONYMS_AS_WORD[word]
    if len(word) >= 5 and len(re.findall(r"[AEIOUÁÉÍÓÚÂÊÔÃÕ]", word)) >= 2:
        return word.lower()  # palavra escrita em maiúsculas ("EDITAL"), não sigla
    return " ".join(LETTERS[c] for c in word)


UPPER = "A-ZÁÉÍÓÚÂÊÔÃÕÇÀ"
CAPS_RUN = re.compile(rf"\b[{UPPER}]{{2,}}(?:[\s—–-]+[{UPPER}]{{2,}})+\b")
SUPERSCRIPT = str.maketrans("⁰¹²³⁴⁵⁶⁷⁸⁹⁻", "0123456789-")


def _caps_run(m: re.Match) -> str:
    """Trechos inteiros em maiúsculas ("CLÁUSULA QUARTA — DO PRAZO") são texto gritado, não siglas."""
    words = re.findall(rf"[{UPPER}]+", m.group(0))
    if all(w in ACRONYMS_AS_WORD or len(w) <= 3 for w in words):
        return m.group(0)
    return m.group(0).lower()


def _power(m: re.Match) -> str:
    exp = int(m.group("exp").translate(SUPERSCRIPT))
    base = _number(m.group("base"), None)
    return f"{base} elevado a {cardinal(exp)}"


TERMOS_TSV = Path(__file__).resolve().parents[3] / "dictionaries" / "termos.tsv"


def load_terms(path: Path = TERMOS_TSV) -> list[tuple[re.Pattern, object]]:
    """Regras do dicionário de termos (abreviações, símbolos, termos estrangeiros)."""
    if not path.exists():
        return []
    abrevs, simbolos, termos = [], [], []
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line.strip() or line.startswith("#"):
            continue
        tipo, original, leitura = (c.strip() for c in line.split("\t")[:3])
        {"abrev": abrevs, "simbolo": simbolos, "termo": termos}[tipo].append((original, leitura))
    rules: list[tuple[re.Pattern, object]] = []
    # mais longos primeiro ("V. Exa." antes de "Exa.", "nºs" antes de "nº")
    for original, leitura in sorted(abrevs, key=lambda x: -len(x[0])):
        only_num = original.endswith("#num")
        original = original.removesuffix("#num")
        variants = {re.escape(original), re.escape(original[:1].upper() + original[1:])}
        alt = "|".join(sorted(variants, key=len, reverse=True))
        tail = r"(?=\s?\d)" if only_num else r"(?=[\s,;:)!?]|$)"
        pat = re.compile(rf"(?<![\w.])(?:{alt}){tail}")
        if original.endswith(".") and not only_num:
            # sem o ponto da abreviação some o fim da frase: devolve o ponto no fim do texto
            rules.append((pat, lambda m, r=leitura: r + ("." if m.end() == len(m.string) else "")))
        else:
            rules.append((pat, lambda m, r=leitura, num=only_num: r + " " if num else r))
    for original, leitura in simbolos:
        rules.append((re.compile(rf"\s?{re.escape(original)}\s?"), lambda m, r=leitura: f" {r} "))
    for original, leitura in sorted(termos, key=lambda x: -len(x[0])):
        rules.append((re.compile(rf"(?<![\w-]){re.escape(original)}(?![\w-])", re.IGNORECASE
                                 if original.islower() else 0), lambda m, r=leitura: r))
    return rules


# Substantivos femininos comuns em documentos, para "2 casas" -> "duas casas".
FEMININE_NEXT = re.compile(
    r"\s(?:casas?|vagas?|parcelas?|pessoas?|vias?|testemunhas?|páginas?|folhas?|cláusulas?|partes?|semanas?|vezes|vez|"
    r"noites?|empresas?|salas?|lojas?|cópias?|multas?|diárias?|cotas?|quotas?|ações|ação|alíneas?|provas?|crianças?|"
    r"mulheres|mulher|famílias?|cadeiras?|mesas?|garagens|garagem|chaves?|notas?|faturas?|áreas?|etapas?|fases?|"
    r"questões|questão|cidades?|horas?|toneladas?|[^\W\d_]+(?:ções|ção|dades|dade|ências|ência|âncias|ância))\b",
    re.IGNORECASE)


def _plain_number(m: re.Match) -> str:
    return _number(m.group("int"), m.group("frac"), feminine=not m.group("frac") and bool(FEMININE_NEXT.match(m.string, m.end())))


RULES: list[tuple[re.Pattern, object]] = [
    (CAPS_RUN, _caps_run),
    *load_terms(),
    (re.compile(r"(?P<base>\d+)(?P<exp>[⁻]?[⁰¹²³⁴⁵⁶⁷⁸⁹]+)"), _power),
    (re.compile(r"\s?×\s?"), lambda m: " vezes "),
    # Documentos lidos dígito a dígito: CPF, CNPJ, CEP, telefones
    (re.compile(r"\b\d{3}\.\d{3}\.\d{3}-\d{2}\b|\b\d{2}\.\d{3}\.\d{3}/\d{4}-\d{2}\b|\b\d{5}-\d{3}\b"),
     lambda m: digits(m.group(0))),
    (re.compile(rf"(?P<sym>R\$|US\$|U\$|€)\s?(?P<int>{NUM})(?:,(?P<frac>\d+))?"
                r"(?:\s(?P<scale>mil|milhão|milhões|bilhão|bilhões|trilhão|trilhões|mi|bi|tri)\b)?"), _money),
    (re.compile(rf"(?P<int>{NUM})(?:,(?P<frac>\d+))?\s?%"), _percent),
    (re.compile(r"\b(?P<d>\d{1,2})/(?P<m>\d{1,2})(?:/(?P<y>\d{4}|\d{2}))?\b"), _date),
    (re.compile(r"\b(?P<h>\d{1,2})h(?P<mi>\d{2})?(?:min)?\b(?:\shoras\b)?"), _time),
    # "art. 487, I, do CPC": romano solto logo após o número do artigo é o inciso
    (re.compile(r"(?P<pre>\b[Aa]rts?\.\s?\d[\d.]*(?:º|°)?,\s)(?P<roman>[IVX]{1,4})(?=[,;.\s]|$)"),
     lambda m: m.group(0) if _roman_to_int(m.group("roman")) is None
     else f"{m.group('pre')}inciso {m.group('roman')}"),
    (re.compile(rf"(?P<kind>\b[Aa]rts?\.|§§|§)\s?(?P<num>{NUM})(?P<mark>º|°|o\b)?"), _legal),
    (re.compile(r"\b(?P<word>[Ii]ncisos?|[Cc]apítulos?|[Tt]ítulos?|[Ll]ivros?|[Ss]eção|[Ss]eções|[Ss]éculos?|[Pp]artes?|[Aa]nexos?)\s"
                r"(?P<roman>[IVXLCDM]+)\b"), _inciso),
    (re.compile(rf"(?P<num>{NUM})(?P<mark>º|ª)"), _ordinal),
    (re.compile(rf"(?P<int>{NUM})(?:,(?P<frac>\d+))?\s?(?P<unit>kWh|km/h|m/s|km²|m²|m³|km|cm|mm|kg|mg|ml|ms|°C|°|MB|GB|TB|KB|mol/L|ha|h|m|g|L)(?![\w²³/])"),
     _unit),
    (re.compile(r"\bmol/L\b"), lambda m: "mol por litro"),
    # palavra longa toda em maiúsculas ("LOCATÁRIO") é palavra, não sigla
    (re.compile(rf"(?<![\w.])[{UPPER}]{{5,}}(?![\w])"),
     lambda m: m.group(0).lower() if len(re.findall("[AEIOUÁÉÍÓÚÂÊÔÃÕ]", m.group(0))) >= 2 else m.group(0)),
    (re.compile(r"(?<![\w.])[A-Z]{2,6}(?![\w]|\.\w)"), _acronym),
    (re.compile(rf"(?<![\w,])(?P<int>{NUM})(?:,(?P<frac>\d+))?(?![\w])"), _plain_number),
]


def _email(m: re.Match) -> str:
    t = m.group(0)
    for a, b in (("@", " arroba "), (".", " ponto "), ("-", " hífen "), ("_", " underline ")):
        t = t.replace(a, b)
    return t


def _phone(m: re.Match) -> str:
    ddd, a, b = m.groups()
    return f"{cardinal(int(ddd))}, {digits(a)}, {digits(b)}"


def _year(y: str) -> str:
    if len(y) == 2:
        y = ("20" if int(y) <= 30 else "19") + y
    return cardinal(int(y))


def _norm_number(m: re.Match) -> str:
    pre = re.sub(r"(?:n|N)\.?[º°]\s?", "número ", m.group("pre"))
    return f"{pre}{_number(m.group('num'), None)}, de {_year(m.group('ano'))}"


def _int_to_roman(n: int) -> str:
    out = ""
    for v, r in ((100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")):
        q, n = divmod(n, v)
        out += r * q
    return out


def _roman_valid(s: str) -> int | None:
    n = _roman_to_int(s)
    return n if n and n < 400 and _int_to_roman(n) == s else None


def _roman_list(m: re.Match) -> str:
    """"incisos XXXV, LIV e LV" e "art. 5º, LXXVIII": cada romano da lista vira número."""
    romanos = re.findall(r"[IVXLC]+", m.group("lista"))
    if any(_roman_valid(r) is None for r in romanos):
        return m.group(0)
    pre = m.group("pre")
    if re.match(r"(?i)arts?\.|artigos?|§|,? ?e \d", pre):
        pre += "incisos " if len(romanos) > 1 else "inciso "
    return pre + re.sub(r"[IVXLC]+", lambda r: cardinal(_roman_valid(r[0])), m.group("lista"))


def _leaves(m: re.Match) -> str:
    """"fls. 12/14 e 20/22": intervalos de folhas."""
    return m.group("pre") + re.sub(rf"({NUM})/({NUM})", lambda x: f"{x[1]} a {x[2]}" if _to_int(x[1]) < _to_int(x[2])
                                   else x[0], m.group("lista"))


def _id_digits(m: re.Match) -> str:
    """RG, conta e agência: dígito a dígito, com pausa entre os blocos e antes do dígito verificador."""
    pre = re.sub(r"[nN]\.?[º°]", "número", m.group("pre"))
    return pre + ", ".join("xis" if g in "xX" else _digit_groups(g) for g in re.split(r"[.\-]", m.group("n")))


def _dotted_date(m: re.Match) -> str:
    d, mo = int(m.group("d")), int(m.group("m"))
    return f"{m.group('d')}/{m.group('m')}/{m.group('y')}" if 1 <= d <= 31 and 1 <= mo <= 12 else m.group(0)


# Palavras curtas que só aparecem em maiúsculas porque a linha está gritada ("LEI Nº 14.133, DE 1º DE ABRIL")
CAPS_WORDS = ("LEI|LEIS|DE|DO|DA|DOS|DAS|EM|NO|NA|NOS|NAS|AO|AOS|OU|COM|POR|PELO|PELA|PARA|QUE|SEM|SOB|UM|UMA|OS|AS|SEÇÃO|"
              "ANO|MÊS|DIA|DIAS|MAIO|RUA|VARA|FORO|RÉU|RÉUS|JUIZ|PENA|ATO|ATA|ITEM|LOTE|TIPO|NOTA|VIA|VIAS|FIM|USO|BEM|BENS|"
              "NÃO|SIM|CASA|CASO|DATA|HORA|PAGO|TERMO|MULTA|PRAZO|VALOR|AUTOR|AUTORA|ANEXO|OBJETO|DANO|DANOS|ENTRE|SOBRE")


def _roman_inciso(m: re.Match) -> str:
    if m.group("r") in ("C", "L"):  # sozinha é letra de alternativa ("C - gama"), não inciso cem
        return f"{m.group('pre')}{LETTERS[m.group('r')]} – "
    n = _roman_to_int(m.group("r"))
    return m.group(0) if n is None else f"{m.group('pre')}inciso {cardinal(n)} – "


def _section_number(m: re.Match) -> str:
    return " ponto ".join(cardinal(int(x)) for x in m.group("n").split(".")) + "."


MONTH_RE = "|".join(MONTHS[1:])
# Regras que olham o documento antes de juntar as linhas (precisam saber onde a linha começa)
DOC_RULES: list[tuple[re.Pattern, object]] = [
    # título sem pontuação (curto, ou todo em maiúsculas), seguido de linha que começa com maiúscula ou
    # número: ganha ponto, para a leitura pausar
    (re.compile(rf"(?m)^(?P<t>[^\n]{{2,60}}?[^\s.,;:!?…]|[^a-zà-ú\n]{{2,140}}?[^\s.,;:!?…])[ \t]*\n"
                rf"(?=\s*[{UPPER}0-9])"), lambda m: m.group("t") + ".\n"),
    (re.compile(r"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b"), _email),
    # --- identificadores e datas com ponto ---
    (re.compile(r"(?P<pre>(?:\b(?:n|N)\.?[º°]\s?)?)(?<![\d.])(?P<n>\d{1,2}\.\d{3}\.\d{3}-[\dxX])(?![\w-])"), _id_digits),
    (re.compile(r"(?P<pre>\b(?:[Aa]gência|[Aa]g\.|[Cc]onta(?: corrente| poupança)?|[Cc]/[Cc]|RG|[Mm]atrícula)\s(?:(?:n|N)\.?[º°]\s?)?)"
                r"(?P<n>\d{3,12}(?:-[\dxX])?)(?![\w-]|[.,]\d)"), _id_digits),
    (re.compile(r"(?<![\d.,/])(?P<d>\d{1,2})\.(?P<m>\d{1,2})\.(?P<y>(?:19|20)\d{2})(?![\d/-]|\.\d)"), _dotted_date),
    # "fls. 23/25": intervalo de folhas
    (re.compile(rf"(?P<pre>\b(?:[Ff]ls?\.|[Ff]olhas?|[Pp]ágs?\.|[Pp]áginas?|[Pp]p\.)\s?)"
                rf"(?P<lista>(?:{NUM})(?:/(?:{NUM}))?(?:(?:,\s|\se\s)(?:{NUM})(?:/(?:{NUM}))?)*)(?![\d/])"),
     _leaves),
    # taxas: "1% a.m.", "12% a.a."; o ponto da abreviação só fica quando fecha a frase
    (re.compile(r"(?i)(?<=%)\s?a\.\s?(?P<u>[mad])\.(?P<fim>(?=\s*(?:$|\n|(?-i:[A-ZÁÉÍÓÚÂÊÔÃÕÇÀ]))))?"),
     lambda m: " ao " + {"m": "mês", "a": "ano", "d": "dia"}[m.group("u").lower()] + ("." if m.group("fim") is not None else "")),
    # duas frações ou duas datas seguidas
    (re.compile(r"(?P<pre>\b(?:[Dd]e|[Ee]ntre|[Dd]ias|[Ee]m|[Aa]té)\s|(?<![\w/]))(?P<a1>\d{1,2})/(?P<b1>\d{1,2})\s"
                r"(?P<lig>a|à|até|e|ou)\s(?P<a2>\d{1,2})/(?P<b2>\d{1,2})(?![\d/])"), _date_pair),
    # listas de romanos: "incisos XXXV e LV", "art. 5º, LXXVIII"
    (re.compile(r"(?P<pre>(?:(?<!\w)(?:[Ii]ncisos?|INCISOS?|[Cc]apítulos|[Tt]ítulos|[Aa]nexos|(?:[Aa]rts?\.|[Aa]rtigos?|§§?)\s?\d[\d.]*(?:º|°|o\b)?,)"
                r"|(?:(?<=[IVXLC]), e \d[\d.]*(?:º|°)?,|(?<=[IVXLC]) e \d[\d.]*(?:º|°)?,))\s)"
                r"(?P<lista>[IVXLC]+(?:(?:,\s|\se\s|,\se\s|\sa\s|\sou\s)[IVXLC]+\b)*)\b"), _roman_list),
    # romano comprido solto ("João XXIII", "Emenda XLV"); "XXX" costuma ser lacuna de modelo
    (re.compile(r"(?<![\w.\-/])(?!XXX\b)[IVXL]{3,8}(?![\w\-/]|\.\w|\s?[-–—]\s)"),
     lambda m: m.group(0) if _roman_valid(m.group(0)) is None else cardinal(_roman_valid(m.group(0)))),
    (re.compile(rf"(?<![\w./-])(?<!- )(?:{CAPS_WORDS})(?![\w.]*\w)"), lambda m: m.group(0).lower()),
    # "1.1. O concurso" no começo da linha: numeração de item
    (re.compile(r"(?m)^\s*(?P<n>\d{1,2}(?:\.\d{1,2})+)\.?(?=\s)"), _section_number),
    # incisos em romano no começo da linha ou depois de ":" / ";": "XXXV - a lei"
    (re.compile(r"(?m)(?P<pre>^\s*|[:;]\s)(?P<r>[IVXLC]{1,8})\s?[-–—]\s"), _roman_inciso),
    # "CAPÍTULO II – DO PREÇO": antes da regra de trecho em maiúsculas, que viraria "ii"
    (re.compile(r"\b(?P<word>INCISOS?|CAPÍTULOS?|TÍTULOS?|LIVROS?|SEÇÃO|SEÇÕES|SÉCULOS?|PARTES?|ANEXOS?)\s"
                r"(?P<roman>[IVXLCDM]+)\b"), lambda m: _inciso(m).lower()),
    (re.compile(r"\b(?P<word>[Cc]láusula|CLÁUSULA)\s(?P<roman>[IVXL]+)\b"), lambda m: _clausula(m).lower()),
    # item sozinho no começo do parágrafo: "(i) renegociar"
    (re.compile(r"(?m)^\s*\((?P<r>[ivx]{1,5})\)(?P<r2>)\s*(?=[^\W\d_]{2,})"), _item_romano),
    # lista "(i) ...; (ii) ...": só quando o texto tem "(ii)", porque "(i)" ou "(v)" sozinho pode ser outra coisa
    (re.compile(r"\((?P<r>[ivx]{1,5})\)\s*(?=(?:.|\n)*\(ii\))|(?<=\W)\((?P<r2>[ivx]{2,5})\)\s*"), _item_romano),
    # "Contrato nº 12/2026", "Pregão nº 90.012/2026"
    (re.compile(rf"(?P<pre>\b(?:n|N)\.?[º°]\s?)(?P<num>{NUM})/(?P<ano>(?:19|20)\d{{2}})\b"), _norm_number),
    # "Dom Pedro II", "João Paulo II": ordinal até o décimo
    (re.compile(r"(?P<n>\b(?:Pedro|Paulo|Bento|Luís|João|Isabel|Carlos)\s)(?P<r>[IVX]{1,4})\b(?!\.)"),
     lambda m: m.group(0) if (_roman_valid(m["r"]) or 99) > 10 
     else m["n"] + ordinal(_roman_valid(m["r"]), feminine=m["n"].startswith("Isabel"))),
    # palavra em maiúsculas com acento não é sigla: "JOSÉ"
    (re.compile(rf"(?<![\w.])(?=[A-Z]*[ÁÉÍÓÚÂÊÔÃÕÇÀ])[{UPPER}]{{2,}}(?![\w])"), lambda m: m.group(0).lower()),
    # alternativa de prova: "B - beta", "D) delta"
    (re.compile(r"(?m)^(?P<e>\s*)(?P<l>[B-DF-HJ-NP-TWYZ])(?P<s>\s?[-–—)]\s)"), lambda m: m["e"] + LETTERS[m["l"]] + m["s"]),
    # preço por unidade: "por kWh", "R$ 15,00/m²", "R$ 900,00/mês"
    (re.compile(r"(?:\bpor\s|(?<=\d)/)(?P<u>kWh|km²|m²|m³|km|kg|ha|h|g|L|mês|dia|ano|hora|unidade|pessoa)(?![\w²³/])"),
     lambda m: ("" if m[0].startswith("por") else " ") + "por " + (UNITS[m["u"]][0] if m["u"] in UNITS else m["u"])),
    # "XV de Novembro"
    (re.compile(rf"\b(?P<r>[IVXL]{{1,6}})(?= de (?:{MONTH_RE})\b)", re.IGNORECASE),
     lambda m: m.group(0) if _roman_to_int(m.group("r").upper()) is None
     else cardinal(_roman_to_int(m.group("r").upper()))),
    # "Lei nº 8.245/91", "Decreto nº 9.508/2018", "EDITAL Nº 03/2027"
    (re.compile(r"(?P<pre>\b(?:[Ll]ei|LEI|[Dd]ecreto|DECRETO|[Ee]dital|EDITAL|[Rr]esolução|RESOLUÇÃO|[Pp]ortaria|"
                r"PORTARIA|[Mm]edida [Pp]rovisória|[Ii]nstrução [Nn]ormativa)(?:\s+[Cc]omplementar)?\s+"
                r"(?:(?:n|N)\.?[º°]\s?)?)(?P<num>\d{1,3}(?:\.\d{3})+|\d+)/(?P<ano>\d{4}|\d{2})\b"), _norm_number),
    # processo no padrão do CNJ: 0001234-56.2026.8.26.0100
    (re.compile(r"(?i)\bn\.?[º°]\s?(?=\d{7}-\d{2}\.\d{4}\.)"), lambda m: "número "),
    # "item 3.2.1", mesmo no meio da frase
    (re.compile(r"(?<![\d.,/])\d{1,2}(?:\.\d{1,2}){2,4}(?![\d/-]|\.\d)"),
     lambda m: " ponto ".join(cardinal(int(x)) for x in m.group(0).split("."))),
    (re.compile(r"\b(\d{7})-(\d{2})\.(\d{4})\.(\d)\.(\d{2})\.(\d{4})\b"),
     lambda m: ", ".join(digits(g) for g in m.groups())),
    # sinal negativo colado ao número; no começo da linha, só com moeda ou %, porque "-2 cadeiras" pode ser lista
    (re.compile(r"(?:(?<=[^\S\n])|(?<=[(:]))[-−](?=(?:R\$|US\$|€)?\s?\d)"), lambda m: "menos "),
    (re.compile(r"(?m)^[-−](?=(?:R\$|US\$|€)\s?\d|\d[\d.,]*\s?%)"), lambda m: "menos "),
    # "14:30"; com um dígito só ("9:30") precisa de "às", "das"..., porque "1:50" pode ser escala
    (re.compile(r"(?<![\d:.,])(?<!escala )(?<!proporção )(?P<h>[01]\d|2[0-3]):(?P<mi>[0-5]\d)(?::[0-5]\d)?(?![\d:])(?:\s?(?:horas|hrs?|hs|h)\b)?"), _time),
    (re.compile(r"(?i)(?<=\b[àd]s )(?P<h>\d):(?P<mi>[0-5]\d)(?![\d:])(?:\s?(?:horas|hrs?|hs|h)\b)?"), _time),
    # telefone: (11) 98765-4321
    (re.compile(r"\((\d{2})\)\s?(\d{4,5})-(\d{4})\b"), _phone),
    # "São Paulo/SP", "IPCA/IBGE"
    (re.compile(r"(?<=[^\W\d_])/(?=[A-Z]{2,})"), lambda m: ", "),
]


def _dedupe_extenso(text: str) -> str:
    """Contratos repetem o número por extenso: "30 (trinta) meses" é lido uma vez só."""

    def repl(m: re.Match) -> str:
        a = re.findall(r"[^\W_]+", _apply(m.group("num")).lower())
        b = re.findall(r"[^\W_]+", m.group("ext").lower())
        clean = [w for w in a if w != "e"], [w for w in b if w != "e"]
        return m.group("num") if clean[0] == clean[1] else m.group(0)

    # fração com o extenso ao lado: vale o que está escrito, "1/3 (um terço)" -> "um terço"
    text = re.sub(r"(?<![\d/])\d{1,3}/\d{1,3}\s?\((?P<ext>[^()\d]*\b(?:mei[oa]s?|metade|terços?|quart[oa]s?|quintos?|sextos?|"
                  r"sétimos?|oitavos?|nonos?|décimos?|avos|centésimos?)\b[^()\d]*)\)", lambda m: m.group("ext").strip(), text)
    # "2 (duas) testemunhas": o gênero certo é o do extenso
    def fem(m: re.Match) -> str:
        n = _to_int(m.group("num"))
        ext = " ".join(m.group("ext").lower().split())
        return ext if ext != cardinal(n) and ext == cardinal(n, feminine=True) else m.group(0)

    text = re.sub(rf"(?<![\w.,/$])(?P<num>{NUM})\s?\((?P<ext>[^()\d]{{2,120}})\)", fem, text)
    return re.sub(r"(?P<num>(?:R\$\s?)?\d[\d.,]*(?:\s?%)?)\s?\((?P<ext>[^()\d]{2,120})\)", repl, text)


def _apply(out: str) -> str:
    for pattern, repl in RULES:
        out = pattern.sub(repl, out)
    return out


_NUM_WORDS = "|".join(sorted({w for n in [*range(20), *range(20, 100, 10), *range(100, 1000, 100), 1000]
                              for w in (cardinal(n), cardinal(n, feminine=True))}, key=len, reverse=True))
# número que sobrou com barra ("autos 23/25"): dito como está escrito
NUMBER_SLASH = re.compile("|".join(rf"(?<=\b{w})/(?=(?:{_NUM_WORDS})\b)" for w in _NUM_WORDS.split("|")))


def normalize(text: str) -> str:
    out = text.replace("­", "")  # hífen invisível que vem de PDFs
    out = re.sub(r"(\w)-\n(\w)", r"\1\2", out)  # palavra quebrada no fim da linha
    for pattern, repl in DOC_RULES:
        out = pattern.sub(repl, out)
    out = re.sub(r"\s+", " ", out).strip()
    out = _dedupe_extenso(out)
    out = _apply(out)
    out = NUMBER_SLASH.sub(" barra ", out)
    return re.sub(r"\s{2,}", " ", out).strip()
