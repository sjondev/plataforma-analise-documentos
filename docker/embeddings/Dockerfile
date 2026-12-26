# Embeddings leves (ONNX, só CPU) com o mesmo modelo e a mesma API da imagem semitechnologies/transformers-inference.
# Ver docs/avaliacoes/embeddings-imagem-menor.md.
FROM python:3.12-slim AS model
RUN pip install --no-cache-dir huggingface_hub==0.27.1 nltk==3.9.1
RUN python -c "from huggingface_hub import hf_hub_download as d; r='sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2'; [d(r, f, local_dir='/model') for f in ('onnx/model.onnx', 'tokenizer.json')]" \
 && mv /model/onnx/model.onnx /model/model.onnx && rm -rf /model/onnx /model/.cache \
 && python -m nltk.downloader -d /nltk_data punkt_tab

FROM python:3.12-slim
RUN pip install --no-cache-dir onnxruntime==1.20.1 tokenizers==0.21.0 numpy==2.2.1 nltk==3.9.1 \
 && useradd --uid 10001 --no-create-home embeddings
COPY --from=model /model /model
COPY --from=model /nltk_data /usr/share/nltk_data
COPY server.py /app/server.py
USER 10001
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=20s CMD python -c "import urllib.request; urllib.request.urlopen('http://localhost:8080/.well-known/ready')"
CMD ["python", "/app/server.py"]
