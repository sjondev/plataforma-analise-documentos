# Avaliação: imagem menor para os embeddings

Data: 2026-12-02. Resultado: a plataforma passou a usar uma imagem própria (`docker/embeddings`), 14 vezes menor,
com os mesmos vetores.

## Problema

A imagem `semitechnologies/transformers-inference:sentence-transformers-paraphrase-multilingual-MiniLM-L12-v2`
tem 8,8 GB para baixar e 21,1 GB descompactada (amd64), porque traz PyTorch com CUDA. Só usamos CPU.

## O que foi feito

Imagem nova em `docker/embeddings`: Python slim, ONNX Runtime (CPU), o mesmo modelo exportado em ONNX
(`onnx/model.onnx` do repositório oficial do modelo no Hugging Face) e um servidor HTTP pequeno com a mesma rota
`POST /vectors`. O cálculo copia o da imagem antiga: divide o texto em frases (nltk, `punkt_tab`), faz a média dos
tokens de cada frase (até 500 tokens) e a média entre as frases. Assim, o índice já gravado no Qdrant continua
valendo, sem reindexar, e a plataforma não mudou uma linha.

## Medições (neste ambiente, limite de 2 CPUs e 2 GB, as duas imagens)

| | semitechnologies | `docker/embeddings` (ONNX) |
| --- | --- | --- |
| Tamanho descompactado | 21,1 GB | 1,47 GB |
| RAM depois de usar | ~835 MB | ~840 MB |
| Frase curta (mediana / p95) | 27 / 33 ms | 12 / 14 ms |
| Trecho longo, 13 frases (mediana / p95) | 87 / 106 ms | 70 / 83 ms |
| Diferença dos vetores (cosseno, 6 textos: curtos, longos, acentos, símbolos, emoji) | — | menor cosseno 0,9999999999997 (iguais) |

Testes de tela (18 no Chromium) passaram com a imagem nova; todas as 40 chamadas de embeddings feitas pelo worker
nesses testes responderam 200.

## Problema achado e corrigido durante a avaliação

O `HttpClient` do .NET manda o JSON em partes (`Transfer-Encoding: chunked`). A primeira versão do servidor só lia
`Content-Length` e respondeu 400; a indexação falhou em silêncio e os testes de tela passaram mesmo assim (a busca
cai para frase exata e palavras quando o sentido não está disponível). Corrigido no servidor. Fica a lição: uma
falha de indexação não aparece nos testes de tela.

## Limites

- Os testes de integração (`PlatformFactory`) e o CI continuam usando a imagem semitechnologies, porque construir a
  imagem nova baixa o modelo (470 MB) do Hugging Face a cada execução. Como os vetores são iguais, os testes valem
  para as duas; a imagem nova foi validada aqui e nos testes de tela.
- Construir a imagem pede internet (PyPI, Hugging Face e o repositório de dados do nltk). Depois de construída,
  roda sem internet.
- RAM não diminuiu. Uma versão quantizada (int8) do modelo usaria menos memória e seria mais rápida, mas os vetores
  mudariam e seria preciso reindexar tudo; não foi feita.
- Embeddings por API (paga) não foram testados: pedem chave e geram custo, e só valem com a sua aprovação.
