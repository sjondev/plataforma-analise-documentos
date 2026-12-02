# syntax=docker/dockerfile:1
# Serviço de voz local (Piper) para gerar o áudio baixável do "Ouvir".
# Build: docker build docker/tts   (contexto = esta pasta)
# A voz é baixada uma vez no build (Hugging Face, versão fixa e conferida por SHA-256) e fica dentro da imagem:
# em execução o container não tem internet nem chave, e o texto dos documentos não sai do servidor.

FROM python:3.12-slim AS voz
# Voz padrão: Faber, português do Brasil, qualidade média (22 kHz). Para trocar, mude os 4 argumentos
# (os SHA-256 aparecem no log do build; vozes em https://huggingface.co/rhasspy/piper-voices).
ARG VOICE=pt_BR-faber-medium
ARG VOICE_URL=https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/pt/pt_BR/faber/medium
ARG VOICE_ONNX_SHA256=858555e3a064209c57088fe6bd70c4c3dc54d03eaa00c45d5ecaf43a33f95aa7
ARG VOICE_JSON_SHA256=7e694de195ae3fc36dd732c445eb04fb49b649854893cb5506b978f0d50a1d6f
WORKDIR /voices
RUN python - <<'EOF'
import hashlib, os, sys, urllib.request

voice, base = os.environ["VOICE"], os.environ["VOICE_URL"]
for ext, expected in ((".onnx", os.environ["VOICE_ONNX_SHA256"]), (".onnx.json", os.environ["VOICE_JSON_SHA256"])):
    name = voice + ext
    urllib.request.urlretrieve(f"{base}/{name}", name)
    digest = hashlib.sha256(open(name, "rb").read()).hexdigest()
    print(f"{name}: sha256 {digest}")
    if digest != expected:
        sys.exit(f"SHA-256 diferente do esperado para {name}: o arquivo mudou ou foi adulterado.")
EOF

FROM python:3.12-slim AS runtime
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1
COPY requirements.txt /app/requirements.txt
RUN pip install -r /app/requirements.txt
COPY --from=voz /voices /voices
COPY server.py /app/server.py
# Usuário sem privilégios; a imagem roda com sistema de arquivos somente leitura (ver docker-compose.yml).
RUN useradd --system --uid 10001 --no-create-home tts
USER 10001
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=5 \
    CMD ["python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8080/health')"]
ENTRYPOINT ["python", "/app/server.py"]
