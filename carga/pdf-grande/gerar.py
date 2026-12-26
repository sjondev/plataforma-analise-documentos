"""Gera um PDF grande e realista (texto corrido, títulos e tabelas) para medir o processamento.

Uso: python3 gerar.py [paginas] [saida.pdf]   (padrão: 1500 páginas, relatorio-grande.pdf)
Precisa de reportlab (pip install reportlab). Determinístico: a mesma entrada gera o mesmo conteúdo.
"""
import random
import sys

from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.platypus import PageBreak, Paragraph, SimpleDocTemplate, Spacer, Table

PAGES = int(sys.argv[1]) if len(sys.argv) > 1 else 1500
OUT = sys.argv[2] if len(sys.argv) > 2 else "relatorio-grande.pdf"
rng = random.Random(42)
WORDS = ("contrato cliente prazo receita despesa auditoria região Nordeste Sudeste política norma relatório "
         "indicador meta trimestre fornecedor estoque logística jurídico cláusula pagamento reajuste índice "
         "processo equipe projeto entrega risco controle qualidade análise resultado crescimento").split()
REGIONS = ["Norte", "Nordeste", "Centro-Oeste", "Sudeste", "Sul"]


def sentence() -> str:
    words = [rng.choice(WORDS) for _ in range(rng.randint(10, 22))]
    return " ".join(words).capitalize() + "."


styles = getSampleStyleSheet()
story = []
for page in range(1, PAGES + 1):
    story.append(Paragraph(f"Capítulo {page // 20 + 1} — Seção {page}", styles["Heading2"]))
    for _ in range(4):
        story.append(Paragraph(" ".join(sentence() for _ in range(5)), styles["BodyText"]))
        story.append(Spacer(1, 6))
    if page % 10 == 0:
        rows = [["Região", "Receita", "Meta", "Variação"]]
        for region in REGIONS:
            revenue = rng.randint(100, 999)
            target = rng.randint(100, 999)
            rows.append([region, f"{revenue}", f"{target}", f"{(revenue - target) / target:+.0%}"])
        story.append(Table(rows))
    story.append(PageBreak())

SimpleDocTemplate(OUT, pagesize=A4, title="Relatório grande de teste").build(story)
print(OUT)
