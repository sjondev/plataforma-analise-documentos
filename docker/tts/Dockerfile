# Serviço de voz local (Piper) para gerar o áudio baixável do "Ouvir".
# Build: docker build docker/tts   (contexto = esta pasta)
# A voz é baixada uma vez no build (Hugging Face, versão fixa e conferida por SHA-256) e fica dentro da imagem:
# em execução o container não tem internet nem chave, e o texto dos documentos não sai do servidor.

FROM python:3.12-slim AS voz
# Vozes grátis em português do Brasil, qualidade média (22 kHz), todas com dataset CC0. Para incluir outra, acrescente
# uma entrada "nome sha256_onnx sha256_json [versão];" (os SHA-256 aparecem no log do build; vozes em
# https://huggingface.co/rhasspy/piper-voices). A voz padrão é DEFAULT_VOICE, no estágio final.
# O Cadu vem de um commit mais novo do repositório (o mesmo medido no Neural Voice Studio); as outras, da v1.0.0.
ARG VOICES_REPO_URL=https://huggingface.co/rhasspy/piper-voices
ARG VOICES_REVISION=v1.0.0
ARG VOICES="pt_BR-faber-medium 858555e3a064209c57088fe6bd70c4c3dc54d03eaa00c45d5ecaf43a33f95aa7 7e694de195ae3fc36dd732c445eb04fb49b649854893cb5506b978f0d50a1d6f; \
pt_BR-cadu-medium d5a662e3f606d5a49dd29ba9ce90c304ae45dd9543f8b0c773bcb0de282499de 28c27ae86debf5e304176c5be533bbb3a483e456f42272eeb7dbfede48dae741 6992629d6fdfcf57cbf19cae34e747a532a390f6; \
pt_BR-jeff-medium 3a6f4c46355813c2b7bbc4d16b6d13d60ed72074b952a393baace82a7d0c94b5 7bf8145b572b36806f5ce0f1d3322b6711975bc7d0473e8d36fced4a9ec0030d"
WORKDIR /voices
COPY baixar_voz.py /tmp/baixar_voz.py
RUN python /tmp/baixar_voz.py && rm /tmp/baixar_voz.py

FROM python:3.12-slim AS runtime
ENV DEFAULT_VOICE=pt_BR-cadu-medium PYTHONPATH=/app/voz-cadu/src PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1
COPY requirements.txt /app/requirements.txt
RUN pip install -r /app/requirements.txt
COPY --from=voz /voices /voices
COPY voz-cadu /app/voz-cadu
COPY server.py /app/server.py
# Usuário sem privilégios; a imagem roda com sistema de arquivos somente leitura (ver docker-compose.yml).
RUN useradd --system --uid 10001 --no-create-home tts
USER 10001
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=5 \
    CMD ["python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8080/health')"]
ENTRYPOINT ["python", "/app/server.py"]
