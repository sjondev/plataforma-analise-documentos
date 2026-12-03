"""Baixa as vozes do Piper no build da imagem e confere o SHA-256 de cada arquivo (usado só no Dockerfile).

VOICES: vozes separadas por ";", cada uma no formato "nome sha256_do_onnx sha256_do_json" (ex.: "pt_BR-faber-medium abc... def...").
O endereço sai do nome: <VOICES_BASE_URL>/<idioma>/<idioma_região>/<voz>/<qualidade>/<nome>.onnx
"""

import hashlib
import os
import sys
import urllib.request

base = os.environ["VOICES_BASE_URL"].rstrip("/")
for line in os.environ["VOICES"].split(";"):
    if not line.strip():
        continue
    name, onnx_sha, json_sha = line.split()
    locale, speaker, quality = name.split("-")
    folder = f"{base}/{locale.split('_')[0]}/{locale}/{speaker}/{quality}"
    for ext, expected in ((".onnx", onnx_sha), (".onnx.json", json_sha)):
        file = name + ext
        urllib.request.urlretrieve(f"{folder}/{file}", file)
        with open(file, "rb") as f:
            digest = hashlib.sha256(f.read()).hexdigest()
        print(f"{file}: sha256 {digest}")
        if digest != expected:
            sys.exit(f"SHA-256 diferente do esperado para {file}: o arquivo mudou ou foi adulterado.")
