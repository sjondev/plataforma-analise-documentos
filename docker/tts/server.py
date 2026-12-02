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

VOICES_DIR = Path(os.environ.get("VOICES_DIR", "/voices"))
PORT = int(os.environ.get("PORT", "8080"))
MAX_TEXT_CHARS = int(os.environ.get("MAX_TEXT_CHARS", "6000"))
MAX_CONCURRENCY = int(os.environ.get("MAX_CONCURRENCY", "2"))
MP3_KBPS = int(os.environ.get("MP3_KBPS", "48"))
# Pausa entre frases (segundos): deixa a leitura mais natural do que as frases coladas.
SENTENCE_SILENCE = float(os.environ.get("SENTENCE_SILENCE", "0.25"))
# Pausa entre parágrafos (o texto separa parágrafos com uma linha em branco, "\n\n") e depois de títulos.
PARAGRAPH_SILENCE = float(os.environ.get("PARAGRAPH_SILENCE", "0.7"))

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


def synthesize_mp3(text: str, voice: PiperVoice, speed: float) -> tuple[bytes, float]:
    """Gera o MP3 do texto. Devolve os bytes e a duração em segundos."""
    rate = voice.config.sample_rate
    encoder = lameenc.Encoder()
    encoder.set_bit_rate(MP3_KBPS)
    encoder.set_in_sample_rate(rate)
    encoder.set_channels(1)
    encoder.set_quality(5)  # 2 = melhor, 7 = mais rápido; 5 é bom para voz

    # length_scale > 1 deixa a fala mais lenta; a velocidade pedida é o inverso.
    config = SynthesisConfig(length_scale=1.0 / speed)
    sentence_pause = np.zeros(int(rate * SENTENCE_SILENCE), dtype=np.int16).tobytes()
    paragraph_pause = np.zeros(int(rate * max(0.0, PARAGRAPH_SILENCE - SENTENCE_SILENCE)), dtype=np.int16).tobytes()
    out = bytearray()
    samples = 0
    paragraphs = [p.strip() for p in text.split("\n\n") if p.strip()]
    for index, paragraph in enumerate(paragraphs):
        for chunk in voice.synthesize(paragraph, syn_config=config):
            pcm = chunk.audio_int16_bytes
            out += encoder.encode(pcm)
            out += encoder.encode(sentence_pause)
            samples += (len(pcm) + len(sentence_pause)) // 2
        if index < len(paragraphs) - 1:
            out += encoder.encode(paragraph_pause)
            samples += len(paragraph_pause) // 2
    out += encoder.flush()
    return bytes(out), samples / rate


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
