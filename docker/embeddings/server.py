"""
Serviço de embeddings leve: o mesmo modelo (paraphrase-multilingual-MiniLM-L12-v2) em ONNX, só com CPU.
Responde a mesma API e calcula o mesmo vetor da imagem semitechnologies/transformers-inference (POST /vectors):
divide o texto em frases (nltk), faz a média dos tokens de cada frase (até 500 tokens) e a média das frases.
Assim os vetores já gravados no Qdrant continuam valendo. O modelo fica dentro da imagem: roda sem internet e o
texto não sai do servidor.
"""

import json
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import nltk
import numpy as np
import onnxruntime as ort
from tokenizers import Tokenizer

MODEL_DIR = os.environ.get("MODEL_DIR", "/model")
MAX_TOKENS = 500  # o mesmo corte por frase da imagem semitechnologies
MAX_BODY = 1_000_000

tokenizer = Tokenizer.from_file(os.path.join(MODEL_DIR, "tokenizer.json"))
tokenizer.enable_truncation(MAX_TOKENS)
tokenizer.enable_padding()
BATCH = 25  # frases por chamada do modelo, como na imagem semitechnologies
options = ort.SessionOptions()
options.intra_op_num_threads = int(os.environ.get("THREADS", "2"))
session = ort.InferenceSession(os.path.join(MODEL_DIR, "model.onnx"), options, providers=["CPUExecutionProvider"])
inputs = {i.name for i in session.get_inputs()}


def embed(text: str) -> list[float]:
    sentences = nltk.sent_tokenize(" ".join(text.split())) or [""]
    total = np.zeros(session.get_outputs()[0].shape[-1] or 384, dtype=np.float32)
    for start in range(0, len(sentences), BATCH):
        encodings = tokenizer.encode_batch(sentences[start : start + BATCH])
        ids = np.array([e.ids for e in encodings], dtype=np.int64)
        mask = np.array([e.attention_mask for e in encodings], dtype=np.int64)
        feed = {"input_ids": ids, "attention_mask": mask}
        if "token_type_ids" in inputs:
            feed["token_type_ids"] = np.zeros_like(ids)
        hidden = session.run(None, feed)[0]
        # Média dos tokens de cada frase (masked mean), somada.
        weights = mask[..., None].astype(np.float32)
        total += ((hidden * weights).sum(axis=1) / np.clip(weights.sum(axis=1), 1e-9, None)).sum(axis=0)
    return (total / len(sentences)).astype(float).tolist()


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def _send(self, status: int, body: dict | None = None) -> None:
        data = json.dumps(body).encode() if body is not None else b""
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _read_body(self) -> bytes | None:
        # O HttpClient do .NET manda JSON em partes (Transfer-Encoding: chunked), sem Content-Length.
        if "chunked" in (self.headers.get("Transfer-Encoding") or "").lower():
            body = b""
            while True:
                size = int(self.rfile.readline().split(b";")[0].strip() or b"0", 16)
                if size == 0:
                    self.rfile.readline()
                    return body
                body += self.rfile.read(size)
                self.rfile.readline()
                if len(body) > MAX_BODY:
                    return None
        length = int(self.headers.get("Content-Length") or 0)
        if length <= 0 or length > MAX_BODY:
            return None
        return self.rfile.read(length)

    def do_GET(self) -> None:  # noqa: N802
        if self.path in ("/.well-known/ready", "/.well-known/live"):
            self._send(204)
        elif self.path == "/meta":
            self._send(200, {"model": "paraphrase-multilingual-MiniLM-L12-v2", "runtime": "onnx-cpu"})
        else:
            self._send(404, {"error": "not found"})

    def do_POST(self) -> None:  # noqa: N802
        if self.path != "/vectors":
            self._send(404, {"error": "not found"})
            return
        body = self._read_body()
        if not body:
            self._send(400, {"error": "corpo vazio ou grande demais"})
            return
        try:
            text = json.loads(body)["text"]
            if not isinstance(text, str):
                raise ValueError
        except (ValueError, KeyError, TypeError):
            self._send(400, {"error": "esperado {\"text\": \"...\"}"})
            return
        vector = embed(text)
        self._send(200, {"text": text, "vector": vector, "dim": len(vector)})

    def log_message(self, format: str, *args: object) -> None:  # sem log de texto de documento
        pass


if __name__ == "__main__":
    ThreadingHTTPServer(("0.0.0.0", int(os.environ.get("PORT", "8080"))), Handler).serve_forever()
