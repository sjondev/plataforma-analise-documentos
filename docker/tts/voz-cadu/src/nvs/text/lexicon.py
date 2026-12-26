"""Léxico de pronúncia: palavra -> sons (fonemas IPA) que o modelo deve receber.

O arquivo é um JSON simples, editado pelo painel (`nvs painel`) ou à mão:

    {"versao": 1, "palavras": {"artigo": {"fonemas": "ˌaxtʃˈiɡʊ", "nota": "R forte"}}}

As chaves são a palavra em minúsculas, sem pontuação.
"""

from __future__ import annotations

import json
import re
import unicodedata
from dataclasses import dataclass, field
from pathlib import Path

WORD_RE = re.compile(r"[^\W\d_]+(?:[-'][^\W\d_]+)*", re.UNICODE)


def word_key(word: str) -> str:
    """Chave do léxico: minúsculas, NFC, sem pontuação nas pontas."""
    match = WORD_RE.search(unicodedata.normalize("NFC", word))
    return match.group(0).lower() if match else ""


@dataclass
class Lexicon:
    path: Path | None = None
    words: dict[str, dict[str, str]] = field(default_factory=dict)

    @classmethod
    def load(cls, path: Path | str) -> Lexicon:
        path = Path(path)
        if not path.exists():
            return cls(path=path)
        data = json.loads(path.read_text(encoding="utf-8"))
        return cls(path=path, words=dict(data.get("palavras", {})))

    def save(self) -> None:
        if self.path is None:
            raise ValueError("léxico sem caminho")
        self.path.parent.mkdir(parents=True, exist_ok=True)
        data = {"versao": 1, "palavras": dict(sorted(self.words.items()))}
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        tmp.replace(self.path)

    def get(self, word: str) -> str | None:
        entry = self.words.get(word_key(word))
        return entry["fonemas"] if entry else None

    def set(self, word: str, phonemes: str, note: str = "") -> str:
        key = word_key(word)
        if not key:
            raise ValueError(f"palavra inválida: {word!r}")
        if not phonemes.strip():
            raise ValueError("fonemas vazios")
        self.words[key] = {"fonemas": phonemes.strip(), "nota": note.strip()}
        return key

    def remove(self, word: str) -> bool:
        return self.words.pop(word_key(word), None) is not None
