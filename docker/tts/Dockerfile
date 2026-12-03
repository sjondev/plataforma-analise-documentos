# Serviço de voz local (Piper) para gerar o áudio baixável do "Ouvir".
# Build: docker build docker/tts   (contexto = esta pasta)
# A voz é baixada uma vez no build (Hugging Face, versão fixa e conferida por SHA-256) e fica dentro da imagem:
# em execução o container não tem internet nem chave, e o texto dos documentos não sai do servidor.

FROM python:3.12-slim AS voz
# Vozes grátis em português do Brasil, qualidade média (22 kHz), todas com dataset CC0. Para incluir outra, acrescente
# uma entrada "nome sha256_onnx sha256_json;" (os SHA-256 aparecem no log do build; vozes em
# https://huggingface.co/rhasspy/piper-voices). A voz padrão é DEFAULT_VOICE, no estágio final.
ARG VOICES_BASE_URL=https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0
ARG VOICES="pt_BR-faber-medium 858555e3a064209c57088fe6bd70c4c3dc54d03eaa00c45d5ecaf43a33f95aa7 7e694de195ae3fc36dd732c445eb04fb49b649854893cb5506b978f0d50a1d6f; \
pt_BR-cadu-medium 765f0809a6ea9035d4a6d0d008dbf8876e68b2dd32029312672fa8f405bdb535 5fe03aa3d4901880554905b12075713cd552598c8a350455a1ec73f8b4e6be19; \
pt_BR-jeff-medium 3a6f4c46355813c2b7bbc4d16b6d13d60ed72074b952a393baace82a7d0c94b5 7bf8145b572b36806f5ce0f1d3322b6711975bc7d0473e8d36fced4a9ec0030d"
WORKDIR /voices
COPY baixar_voz.py /tmp/baixar_voz.py
RUN python /tmp/baixar_voz.py && rm /tmp/baixar_voz.py

FROM python:3.12-slim AS runtime
ENV DEFAULT_VOICE=pt_BR-faber-medium PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1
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
