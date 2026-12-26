"""Serviço de voz local (texto -> MP3) com o Piper.

Roda sem internet e sem chave: as vozes já vêm dentro da imagem (pasta VOICES_DIR, arquivos .onnx + .onnx.json).
Só a API e o worker falam com ele, pela rede interna "dados". Nada do texto é guardado aqui.

Rotas:
  GET  /health       -> 200 quando as vozes estão carregadas
  GET  /voices       -> lista das vozes disponíveis
  POST /synthesize   -> corpo JSON {"text": "...", "voice": "pt_BR-faber-medium", "speed": 1.0}
                        parágrafos separados por linha em branco ("\n\n") ganham uma pausa maior
                        resposta audio/mpeg (MP3 mono); cabeçalho X-Audio-Seconds com a duração
"""

from __future__ import annotations

import hashlib
import json
import logging
import os
import threading
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import lameenc
import numpy as np
from piper import PiperVoice, SynthesisConfig

from nvs.text import normalize  # voz-cadu/src (PYTHONPATH): leitura de números, valores, siglas e artigos

VOICES_DIR = Path(os.environ.get("VOICES_DIR", "/voices"))
PORT = int(os.environ.get("PORT", "8080"))
MAX_TEXT_CHARS = int(os.environ.get("MAX_TEXT_CHARS", "6000"))
MAX_CONCURRENCY = int(os.environ.get("MAX_CONCURRENCY", "2"))
MP3_KBPS = int(os.environ.get("MP3_KBPS", "64"))

# --- Naturalidade -----------------------------------------------------------------------------------------------
# Pausas (segundos) depois de cada frase, conforme a pontuação final. Leitores humanos param mais depois de
# perguntas e exclamações, e menos depois de dois-pontos ou de uma frase cortada no meio.
PAUSE_PERIOD = float(os.environ.get("PAUSE_PERIOD", "0.42"))
PAUSE_QUESTION = float(os.environ.get("PAUSE_QUESTION", "0.55"))
PAUSE_COLON = float(os.environ.get("PAUSE_COLON", "0.34"))
PAUSE_OTHER = float(os.environ.get("PAUSE_OTHER", "0.28"))
# Pausa entre parágrafos (o texto separa parágrafos com uma linha em branco, "\n\n") e depois de títulos.
PARAGRAPH_SILENCE = float(os.environ.get("PARAGRAPH_SILENCE", "0.85"))
# Variação das pausas (+/- fração). Pausas todas iguais soam como máquina; a variação é sempre a mesma para o
# mesmo texto, então o áudio gerado de novo sai idêntico.
PAUSE_JITTER = float(os.environ.get("PAUSE_JITTER", "0.12"))
# Ritmo: valores > 1 deixam a voz um pouco mais calma (vozes sintéticas soam melhor um pouco mais lentas).
BASE_LENGTH_SCALE = float(os.environ.get("BASE_LENGTH_SCALE", "1.15"))
# Variação de entonação (NOISE_SCALE) e de duração dos sons (NOISE_W). Vazio = valor medido para a voz em
# VOICE_TUNING, ou o da própria voz. Variação menor deixa as palavras difíceis mais claras.
NOISE_SCALE = os.environ.get("NOISE_SCALE", "")
NOISE_W = os.environ.get("NOISE_W", "")
# Valores do Cadu aprovados de ouvido pelo dono do projeto (voz-cadu/voz.json). As outras vozes ficam com o padrão delas.
VOICE_TUNING = {"pt_BR-cadu-medium": {"noise_scale": 0.3, "noise_w_scale": 0.2}}
# Volume: todas as frases (e todas as partes do documento) saem no mesmo nível, em dBFS RMS da fala.
TARGET_DBFS = float(os.environ.get("TARGET_DBFS", "-19"))
# Regras de pronúncia aplicadas aos fonemas antes da voz, separadas por vírgula (vazio = nenhuma). Ver RULES.
# O "r" vibrante e o "m"/"n" alongados (r_vibrante, nasais_longas) eram para a voz antiga: o Cadu novo quase não
# viu o "r" vibrante no treino e a voz piora com ele. Ficam disponíveis só para comparação.
# Texto preparado para a voz antes de virar fala: números, valores, datas, siglas, artigos e incisos por extenso.
def _normalize_safe(paragraph: str) -> str:
    """Normaliza um parágrafo; se o normalizador falhar, lê o texto original em vez de perder o áudio inteiro."""
    try:
        return normalize(paragraph)
    except Exception:  # noqa: BLE001 - um trecho estranho não pode derrubar o documento
        log.warning("normalizador falhou em um parágrafo de %d caracteres; usando o texto original", len(paragraph))
        return paragraph


NORMALIZE_TEXT = os.environ.get("NORMALIZE_TEXT", "1").strip().lower() not in ("0", "false", "nao", "não")
PHONEME_RULES = [r.strip() for r in os.environ.get("PHONEME_RULES", "").split(",") if r.strip()]
_VOWELS = set("aeiouɐɛɔɪʊəãõẽĩũy")
_GLIDES = {"j", "w"}
_STRESS = {"ˈ", "ˌ"}
_FRICATIVES = set("fvszʃʒ")
_NASAL_MARK = "\u0303"
CEILING = 10 ** (-1.0 / 20)  # pico máximo de -1 dBFS, sem estalos de saturação no MP3

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
log = logging.getLogger("tts")

# Nomes amigáveis das vozes conhecidas. Outras vozes colocadas na pasta aparecem com o nome do arquivo.
FRIENDLY = {
    "pt_BR-faber-medium": "Faber (masculina, português do Brasil)",
    "pt_BR-cadu-medium": "Cadu (masculina, português do Brasil)",
    "pt_BR-jeff-medium": "Jeff (masculina, português do Brasil)",
    "pt_PT-tugão-medium": "Tugão (masculina, português de Portugal)",
}


def load_voices() -> dict[str, PiperVoice]:
    voices: dict[str, PiperVoice] = {}
    for model in sorted(VOICES_DIR.glob("*.onnx")):
        config = model.with_suffix(".onnx.json")
        if not config.exists():
            log.warning("Voz %s ignorada: falta o arquivo %s", model.name, config.name)
            continue
        voices[model.stem] = PiperVoice.load(model, config_path=config)
        log.info("Voz carregada: %s (%d Hz)", model.stem, voices[model.stem].config.sample_rate)
    return voices


VOICES = load_voices()
_KEY_OF = {id(v): k for k, v in VOICES.items()}
DEFAULT_VOICE = os.environ.get("DEFAULT_VOICE") or next(iter(VOICES), "")
GATE = threading.BoundedSemaphore(MAX_CONCURRENCY)


def voice_info(key: str, voice: PiperVoice) -> dict:
    return {
        "id": key,
        "name": FRIENDLY.get(key, key),
        "language": key.split("-", 1)[0].replace("_", "-"),
        "sampleRate": voice.config.sample_rate,
        "default": key == DEFAULT_VOICE,
    }


def _trim(audio: np.ndarray, rate: int) -> np.ndarray:
    """Corta o silêncio que a voz deixa no começo e no fim da frase (mantém 30 ms), para as pausas ficarem exatas."""
    frame = max(1, rate // 100)  # 10 ms
    n = len(audio) // frame
    if n == 0:
        return audio
    energy = np.sqrt(np.mean(audio[: n * frame].reshape(n, frame) ** 2, axis=1))
    active = np.flatnonzero(energy > max(energy.max() * 0.02, 1e-4))
    if active.size == 0:
        return audio[:0]
    margin = 3
    start = max(0, active[0] - margin) * frame
    end = min(n, active[-1] + 1 + margin) * frame
    return audio[start:end]


def _fade(audio: np.ndarray, rate: int) -> np.ndarray:
    """Rampa de 8 ms nas pontas: evita o clique entre a fala e o silêncio."""
    size = min(len(audio) // 2, int(rate * 0.008))
    if size > 0:
        ramp = np.linspace(0.0, 1.0, size, dtype=np.float32)
        audio[:size] *= ramp
        audio[-size:] *= ramp[::-1]
    return audio


def _coda(phonemes: list[str], i: int) -> bool:
    """Se o fonema i fecha a sílaba: depois dele (pulando acento) não vem vogal nem semivogal ("cartório")."""
    j = i + 1
    while j < len(phonemes) and phonemes[j] in _STRESS:
        j += 1
    return not (j < len(phonemes) and phonemes[j][:1] in _VOWELS | _GLIDES)


# Regras de pronúncia (as mesmas do Neural Voice Studio, src/nvs/text/fonetica.py, mais as antigas do app).
def r_coda_forte(ph: list[str]) -> list[str]:
    """"r" fraco (ɾ) no fim da sílaba vira o "r" de garganta (x), como no Rio e em SP: "artigo", "porta"."""
    return ["x" if p == "ɾ" and _coda(ph, i) else p for i, p in enumerate(ph)]


def nasal_sem_n(ph: list[str]) -> list[str]:
    """Tira o "n" que o espeak-ng põe entre vogal nasal e f/v/s/z/ch/j ("ĩnf" -> "ĩf"): soa estrangeiro."""
    out: list[str] = []
    for i, p in enumerate(ph):
        nxt = ph[i + 1] if i + 1 < len(ph) else ""
        if p == "n" and out and out[-1] == _NASAL_MARK and nxt in _FRICATIVES:
            continue
        out.append(p)
    return out


def lh_lj(ph: list[str]) -> list[str]:
    """"lh" (ʎ) vira "lj", realização comum no Brasil, com sons que o Cadu treinou bem."""
    out: list[str] = []
    for p in ph:
        out.extend(["l", "j"] if p == "ʎ" else [p])
    return out


def r_vibrante(ph: list[str]) -> list[str]:
    """Antiga: "r" do fim de sílaba vibrado (rolado). Feita para a voz antiga; piora o Cadu novo."""
    return ["r" if p == "ɾ" and _coda(ph, i) else p for i, p in enumerate(ph)]


def nasais_longas(ph: list[str]) -> list[str]:
    """Antiga: "m"/"n" do fim de sílaba dobrados. Feita para a voz antiga; não medida no Cadu novo."""
    out: list[str] = []
    for i, p in enumerate(ph):
        out.extend([p, p] if p in ("m", "n", "ŋ") and _coda(ph, i) else [p])
    return out


RULES = {f.__name__: f for f in (r_coda_forte, nasal_sem_n, lh_lj, r_vibrante, nasais_longas)}
_unknown = [r for r in PHONEME_RULES if r not in RULES]
if _unknown:
    raise SystemExit(f"PHONEME_RULES com regra desconhecida: {', '.join(_unknown)}. Opções: {', '.join(RULES)}")


def apply_rules(phonemes: list[str]) -> list[str]:
    for name in PHONEME_RULES:
        phonemes = RULES[name](phonemes)
    return phonemes


def _sentences(voice: PiperVoice, text: str, config: SynthesisConfig):
    """Áudio (float) e fonemas de cada frase, com as regras de pronúncia."""
    for phonemes in voice.phonemize(text):
        if not phonemes:
            continue
        phonemes = apply_rules(phonemes)
        result = voice.phoneme_ids_to_audio(voice.phonemes_to_ids(phonemes), config)
        audio = result[0] if isinstance(result, tuple) else result
        yield np.asarray(audio, dtype=np.float32), phonemes


def _pause_after(phonemes: list[str]) -> float:
    last = next((p for p in reversed(phonemes) if p.strip()), "")
    if last in ("?", "!"):
        return PAUSE_QUESTION
    if last in (".", "…"):
        return PAUSE_PERIOD
    if last in (":", ";"):
        return PAUSE_COLON
    return PAUSE_OTHER


def _speech_level(audio: np.ndarray, rate: int) -> float:
    """RMS só dos trechos com fala (ignora os silêncios), para medir o volume percebido."""
    frame = max(1, rate // 50)  # 20 ms
    n = len(audio) // frame
    if n == 0:
        return 0.0
    energy = np.sqrt(np.mean(audio[: n * frame].reshape(n, frame) ** 2, axis=1))
    voiced = energy[energy > max(energy.max() * 0.1, 1e-4)]
    return float(np.sqrt(np.mean(voiced**2))) if voiced.size else 0.0


def _limit(audio: np.ndarray) -> np.ndarray:
    """Limitador suave: o que passa de 80% do teto é comprimido até o teto, sem cortar a onda."""
    knee = CEILING * 0.8
    over = np.abs(audio) > knee
    if over.any():
        excess = (np.abs(audio[over]) - knee) / (CEILING - knee)
        audio[over] = np.sign(audio[over]) * (knee + (CEILING - knee) * np.tanh(excess))
    return audio


def render(text: str, voice: PiperVoice, speed: float) -> np.ndarray:
    """Texto -> áudio float32 (mono), já com pausas e volume tratados."""
    rate = voice.config.sample_rate
    tuning = VOICE_TUNING.get(_KEY_OF.get(id(voice), ""), {})
    config = SynthesisConfig(
        # length_scale > 1 deixa a fala mais lenta; a velocidade pedida é o inverso.
        length_scale=BASE_LENGTH_SCALE / speed,
        noise_scale=float(NOISE_SCALE) if NOISE_SCALE else tuning.get("noise_scale"),
        noise_w_scale=float(NOISE_W) if NOISE_W else tuning.get("noise_w_scale"),
        # Sem normalizar frase a frase: isso fazia cada frase sair num volume diferente.
        normalize_audio=False,
    )
    rng = np.random.default_rng(int.from_bytes(hashlib.sha256(text.encode("utf-8")).digest()[:8], "little"))

    def silence(seconds: float) -> np.ndarray:
        jitter = 1.0 + rng.uniform(-PAUSE_JITTER, PAUSE_JITTER)
        # Em velocidade maior as pausas encurtam junto, mas menos que a fala (fica mais natural).
        return np.zeros(int(rate * seconds * jitter / speed**0.5), dtype=np.float32)

    pieces: list[np.ndarray] = []
    paragraphs = [p.strip() for p in text.split("\n\n") if p.strip()]
    if NORMALIZE_TEXT:
        paragraphs = [n for n in (_normalize_safe(p) for p in paragraphs) if n]
    for index, paragraph in enumerate(paragraphs):
        sentences = list(_sentences(voice, paragraph, config))
        for position, (audio, phonemes) in enumerate(sentences):
            audio = _fade(_trim(audio - audio.mean(), rate), rate)
            if audio.size == 0:
                continue
            pieces.append(audio)
            last_of_paragraph = position == len(sentences) - 1
            if not last_of_paragraph:
                pieces.append(silence(_pause_after(phonemes)))
        if index < len(paragraphs) - 1:
            pieces.append(silence(PARAGRAPH_SILENCE))
    # Pausa final curta: as partes de um documento longo são emendadas uma depois da outra.
    pieces.append(silence(PAUSE_PERIOD))

    audio = np.concatenate(pieces) if pieces else np.zeros(0, dtype=np.float32)
    level = _speech_level(audio, rate)
    if level > 0:
        audio = audio * (10 ** (TARGET_DBFS / 20) / level)
    return _limit(audio)


def synthesize_mp3(text: str, voice: PiperVoice, speed: float) -> tuple[bytes, float]:
    """Gera o MP3 do texto. Devolve os bytes e a duração em segundos."""
    rate = voice.config.sample_rate
    audio = render(text, voice, speed)
    encoder = lameenc.Encoder()
    encoder.set_bit_rate(MP3_KBPS)
    encoder.set_in_sample_rate(rate)
    encoder.set_channels(1)
    encoder.set_quality(2)  # 2 = melhor qualidade do LAME; a voz é leve, o custo extra é pequeno
    pcm = (np.clip(audio, -1.0, 1.0) * 32767).astype(np.int16).tobytes()
    out = encoder.encode(pcm) + encoder.flush()
    return bytes(out), len(audio) / rate


class Handler(BaseHTTPRequestHandler):
    server_version = "tts-local"
    sys_version = ""

    def log_message(self, fmt, *args):  # noqa: N802 - assinatura da biblioteca
        # Não registra o conteúdo, só a linha da requisição.
        log.info("%s %s", self.address_string(), fmt % args)

    def _json(self, status: int, body: dict | list) -> None:
        data = json.dumps(body, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _error(self, status: int, message: str) -> None:
        self._json(status, {"error": message})

    def do_GET(self):  # noqa: N802
        if self.path == "/health":
            if VOICES:
                return self._json(HTTPStatus.OK, {"status": "ok", "voices": len(VOICES)})
            return self._error(HTTPStatus.SERVICE_UNAVAILABLE, "Nenhuma voz encontrada em " + str(VOICES_DIR))
        if self.path == "/voices":
            return self._json(HTTPStatus.OK, [voice_info(k, v) for k, v in VOICES.items()])
        return self._error(HTTPStatus.NOT_FOUND, "Rota não encontrada.")

    def do_POST(self):  # noqa: N802
        if self.path != "/synthesize":
            return self._error(HTTPStatus.NOT_FOUND, "Rota não encontrada.")
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            return self._error(HTTPStatus.BAD_REQUEST, "Content-Length inválido.")
        if length <= 0:
            return self._error(HTTPStatus.LENGTH_REQUIRED, "Envie o corpo com Content-Length.")
        # JSON pode escapar acentos como \uXXXX (6 bytes por caractere).
        if length > MAX_TEXT_CHARS * 6 + 1024:
            return self._error(HTTPStatus.REQUEST_ENTITY_TOO_LARGE, f"Envie até {MAX_TEXT_CHARS} caracteres por vez.")
        try:
            body = json.loads(self.rfile.read(length))
            text = str(body.get("text", "")).strip()
            key = str(body.get("voice") or DEFAULT_VOICE)
            speed = float(body.get("speed", 1.0))
        except (ValueError, AttributeError):
            return self._error(HTTPStatus.BAD_REQUEST, "Corpo JSON inválido.")
        if not text:
            return self._error(HTTPStatus.BAD_REQUEST, "Texto vazio.")
        if len(text) > MAX_TEXT_CHARS:
            return self._error(HTTPStatus.REQUEST_ENTITY_TOO_LARGE, f"Envie até {MAX_TEXT_CHARS} caracteres por vez.")
        if not 0.5 <= speed <= 2.0:
            return self._error(HTTPStatus.BAD_REQUEST, "A velocidade deve ficar entre 0,5 e 2.")
        voice = VOICES.get(key)
        if voice is None:
            return self._error(HTTPStatus.NOT_FOUND, f"Voz '{key}' não existe neste servidor.")

        with GATE:
            try:
                audio, seconds = synthesize_mp3(text, voice, speed)
            except Exception:  # noqa: BLE001 - qualquer falha do motor vira 500 sem vazar detalhes
                log.exception("Falha ao gerar o áudio")
                return self._error(HTTPStatus.INTERNAL_SERVER_ERROR, "Falha ao gerar o áudio.")

        self.send_response(HTTPStatus.OK)
        self.send_header("Content-Type", "audio/mpeg")
        self.send_header("Content-Length", str(len(audio)))
        self.send_header("X-Audio-Seconds", f"{seconds:.3f}")
        self.end_headers()
        self.wfile.write(audio)


def main() -> None:
    if not VOICES:
        log.error("Nenhuma voz em %s. Confira o build da imagem.", VOICES_DIR)
    server = ThreadingHTTPServer(("0.0.0.0", PORT), Handler)  # noqa: S104 - só na rede interna do Compose
    server.daemon_threads = True
    log.info("Serviço de voz na porta %d (voz padrão: %s)", PORT, DEFAULT_VOICE or "nenhuma")
    server.serve_forever()


if __name__ == "__main__":
    main()
