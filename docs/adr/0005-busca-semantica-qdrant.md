# ADR-0005 — Busca semântica com Qdrant e embeddings locais

- Status: aceito
- Data: 2026-12-02

## Contexto

O chat precisa achar os trechos certos em documentos de milhares de páginas, em português, citando página e seção.
Busca só por palavras falha com sinônimos; busca só semântica falha com números, nomes e códigos exatos.
Os dados de um usuário nunca podem aparecer para outro.

## Decisão

- **Banco vetorial: Qdrant** (container `qdrant/qdrant`, gRPC). Uma coleção por modelo de embeddings
  (`chunks_<modelo>`), para vetores de modelos diferentes nunca se misturarem.
- **Filtro por dono obrigatório**: toda busca passa `owner_id` E a lista de `document_id` como filtro no próprio Qdrant
  (campos indexados como keyword). A assinatura de `IVectorIndex.SearchAsync` exige o dono; não existe busca sem ele.
  Testado em `IntelligenceTests.Outra_pessoa_nao_acessa_...` (busca com outro dono volta vazia).
- **Embeddings locais por padrão**: `sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2` (384 dimensões,
  multilíngue) num container sem internet. O texto dos documentos não sai do servidor para gerar vetores.
  Alternativa: `Embeddings:Provider=OpenAI`.
- **Trechos com contexto** (~1.400 caracteres, sobreposição de 220): cada trecho leva título do documento, seção e
  páginas. Elementos visuais interpretados (gráficos, tabelas) viram trechos próprios.
- **Busca híbrida**: semântica (top 24 no Qdrant) + lexical (SQL Server com collation sem acento, pontuação BM25),
  combinadas por Reciprocal Rank Fusion. Páginas citadas na pergunta ("página 15") entram com peso maior.
  Se o Qdrant ou os embeddings caírem, o chat continua só com a busca lexical e avisa.
- Embeddings em lotes (32) com concorrência limitada (4) e novas tentativas com espera.

## Consequências

- A imagem de embeddings é grande (~20 GB descompactada, inclui PyTorch) e usa ~800 MB de RAM.
  Quem não quiser rodá-la pode usar embeddings da OpenAI ou ficar só com a busca lexical.
- Excluir um documento apaga seus pontos no Qdrant (consumidor `DeleteDocumentIndex`).
- Trocar de modelo de embeddings exige reindexar (`POST /api/v1/documents/{id}/index`).
