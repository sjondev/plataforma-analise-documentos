"""Mede o processamento de um PDF grande no ambiente local (docker compose up).

Uso: python3 medir.py arquivo.pdf
Cria uma conta de teste (confirma pelo Mailpit), envia o PDF e acompanha até o texto e o índice de busca
ficarem prontos, anotando o pico de memória dos workers (docker stats). No fim mede leituras típicas do leitor.
Variáveis: BASE_URL (http://127.0.0.1:3000), MAILPIT_URL (http://127.0.0.1:8025).
"""
import os
import re
import subprocess
import sys
import threading
import time

import requests

BASE = os.environ.get("BASE_URL", "http://127.0.0.1:3000")
MAILPIT = os.environ.get("MAILPIT_URL", "http://127.0.0.1:8025")
PASSWORD = "senha-forte-carga-123"
s = requests.Session()


def csrf() -> dict:
    return {"X-XSRF-TOKEN": s.get(f"{BASE}/api/v1/auth/csrf").json()["token"]}


def login() -> None:
    email = f"pdf-grande-{int(time.time())}@exemplo.com"
    r = s.post(f"{BASE}/api/v1/auth/register", json={"email": email, "password": PASSWORD, "displayName": "PDF grande"}, headers=csrf())
    r.raise_for_status()
    for _ in range(40):
        found = requests.get(f"{MAILPIT}/api/v1/search", params={"query": f"to:{email}"}).json()["messages"]
        if found:
            break
        time.sleep(0.5)
    text = requests.get(f"{MAILPIT}/api/v1/message/{found[0]['ID']}").json()["Text"]
    m = re.search(r"confirmar-email\?userId=([^&\s]+)&(?:amp;)?token=([^\s\"<]+)", text)
    body = {"userId": requests.utils.unquote(m[1]), "token": requests.utils.unquote(m[2])}
    s.post(f"{BASE}/api/v1/auth/confirm-email", json=body, headers=csrf()).raise_for_status()
    s.post(f"{BASE}/api/v1/auth/login", json={"email": email, "password": PASSWORD, "rememberMe": False}, headers=csrf()).raise_for_status()


peak: dict[str, float] = {}
stop = threading.Event()


def to_mib(value: str) -> float:
    number, unit = re.match(r"([\d.]+)\s*([KMG]i?B)", value).groups()
    return float(number) * {"KiB": 1 / 1024, "MiB": 1, "GiB": 1024, "KB": 1 / 1000, "MB": 1, "GB": 1000}[unit]


def watch_memory() -> None:
    while not stop.is_set():
        out = subprocess.run(["docker", "stats", "--no-stream", "--format", "{{.Name}} {{.MemUsage}}"], capture_output=True, text=True).stdout
        for line in out.splitlines():
            name, usage = line.split(" ", 1)
            if any(k in name for k in ("worker", "api-1", "sqlserver", "embeddings", "qdrant")):
                peak[name] = max(peak.get(name, 0), to_mib(usage.split("/")[0].strip()))
        time.sleep(1)


def timed(label: str, url: str, headers: dict | None = None) -> None:
    started = time.perf_counter()
    r = s.get(url, headers=headers)
    r.raise_for_status()
    print(f"  {label}: {(time.perf_counter() - started) * 1000:.0f} ms ({len(r.content) / 1024:.0f} KB)")


def main(path: str) -> None:
    login()
    threading.Thread(target=watch_memory, daemon=True).start()
    started = time.perf_counter()
    with open(path, "rb") as f:
        r = s.post(f"{BASE}/api/v1/documents", files={"file": (os.path.basename(path), f, "application/pdf")}, headers=csrf())
    r.raise_for_status()
    doc = r.json()
    print(f"Envio (upload + antivírus): {time.perf_counter() - started:.1f} s")
    ready = indexed = None
    while True:
        d = s.get(f"{BASE}/api/v1/documents/{doc['id']}").json()
        now = time.perf_counter() - started
        if ready is None and d["status"] in ("Ready", "Failed"):
            ready = now
            print(f"Texto pronto ({d['status']}, {d.get('pageCount')} páginas): {now:.1f} s")
        if indexed is None and d.get("indexStatus") in ("Indexed", "Failed"):
            indexed = now
            print(f"Índice de busca ({d['indexStatus']}): {now:.1f} s")
        if ready and indexed:
            break
        if now > 3600:
            print("Tempo esgotado (1 h)")
            break
        time.sleep(2)
    stop.set()
    print("Pico de memória:")
    for name, mib in sorted(peak.items()):
        print(f"  {name}: {mib:.0f} MiB")
    print("Leituras do leitor:")
    n = d.get("pageCount") or 1
    timed("detalhe do documento", f"{BASE}/api/v1/documents/{doc['id']}")
    timed("texto de 50 páginas do fim", f"{BASE}/api/v1/documents/{doc['id']}/pages?from={max(1, n - 49)}&to={n}")
    timed("relatório de cobertura", f"{BASE}/api/v1/documents/{doc['id']}/coverage")
    timed("busca no conteúdo", f"{BASE}/api/v1/search?q=Nordeste&documentId={doc['id']}")
    timed("primeiros 64 KB do PDF (Range)", f"{BASE}/api/v1/documents/{doc['id']}/file", {"Range": "bytes=0-65535"})


if __name__ == "__main__":
    main(sys.argv[1])
