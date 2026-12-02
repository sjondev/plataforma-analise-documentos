"""Baixa a voz do Piper no build da imagem e confere o SHA-256 (usado só no Dockerfile)."""

import hashlib
import os
import sys
import urllib.request

voice, base = os.environ["VOICE"], os.environ["VOICE_URL"]
for ext, expected in ((".onnx", os.environ["VOICE_ONNX_SHA256"]), (".onnx.json", os.environ["VOICE_JSON_SHA256"])):
    name = voice + ext
    urllib.request.urlretrieve(f"{base}/{name}", name)
    with open(name, "rb") as f:
        digest = hashlib.sha256(f.read()).hexdigest()
    print(f"{name}: sha256 {digest}")
    if digest != expected:
        sys.exit(f"SHA-256 diferente do esperado para {name}: o arquivo mudou ou foi adulterado.")
