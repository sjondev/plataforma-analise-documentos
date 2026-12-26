# Leitura de textos da voz Cadu (cópia do Neural Voice Studio)

Copiado do pacote `voz-cadu` do Neural Voice Studio, commit ea6f46d. **Não edite aqui**: as mudanças são feitas
no Neural Voice Studio, e esta pasta é substituída pela cópia nova.

- `src/nvs/text/`: `normalize()` lê números, valores, datas, siglas, artigos, incisos, cláusulas e listas de
  contratos, leis e editais por extenso ("R$ 2.450,00" vira "dois mil quatrocentos e cinquenta reais").
- `dictionaries/termos.tsv`: abreviações, símbolos e termos. Precisa ficar nesta posição relativa.
- `voz.json`: modelo, parâmetros e regras de som aprovados (referência; o serviço usa os mesmos valores).

O `server.py` chama `normalize()` em cada parágrafo antes da voz (`NORMALIZE_TEXT=1`, padrão).
