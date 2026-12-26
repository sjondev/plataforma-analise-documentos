"""Baixa as vozes do Piper no build da imagem e confere o SHA-256 de cada arquivo (usado só no Dockerfile).

VOICES: vozes separadas por ";", cada uma no formato "nome sha256_do_onnx sha256_do_json [versão]"
(ex.: "pt_BR-faber-medium abc... def..."). A versão (tag ou commit do repositório rhasspy/piper-voices) é opcional;
sem ela vale VOICES_REVISION. O endereço sai do nome:
<VOICES_REPO_URL>/resolve/<versão>/<idioma>/<idioma_região>/<voz>/<qualidade>/<nome>.onnx
"""

import hashlib
import os
import sys
import urllib.request

repo = os.environ["VOICES_REPO_URL"].rstrip("/")
default_revision = os.environ["VOICES_REVISION"]
for line in os.environ["VOICES"].split(";"):
    if not line.strip():
        continue
    name, onnx_sha, json_sha, *revision = line.split()
    locale, speaker, quality = name.split("-")
    folder = f"{repo}/resolve/{revision[0] if revision else default_revision}/{locale.split('_')[0]}/{locale}/{speaker}/{quality}"
    for ext, expected in ((".onnx", onnx_sha), (".onnx.json", json_sha)):
        file = name + ext
        urllib.request.urlretrieve(f"{folder}/{file}", file)
        with open(file, "rb") as f:
            digest = hashlib.sha256(f.read()).hexdigest()
        print(f"{file}: sha256 {digest}")
        if digest != expected:
            sys.exit(f"SHA-256 diferente do esperado para {file}: o arquivo mudou ou foi adulterado.")
