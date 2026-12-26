import type { PDFDocumentProxy } from 'pdfjs-dist';

type PdfJs = typeof import('pdfjs-dist');

let library: Promise<PdfJs> | null = null;

/**
 * Carrega o pdf.js só quando o leitor abre (não pesa nas outras telas).
 * Usa a versão "legacy", compatível com iPhones com iOS mais antigo.
 */
export function loadPdfJs(): Promise<PdfJs> {
  library ??= import('pdfjs-dist/legacy/build/pdf.mjs').then((pdfjs) => {
    pdfjs.GlobalWorkerOptions.workerSrc = new URL('pdfjs-dist/legacy/build/pdf.worker.min.mjs', import.meta.url).toString();
    return pdfjs as unknown as PdfJs;
  });
  return library;
}

/** Abre o PDF baixando só as partes necessárias (a API responde com Range/206). */
export async function openPdf(url: string): Promise<PDFDocumentProxy> {
  const pdfjs = await loadPdfJs();
  return pdfjs.getDocument({
    url,
    withCredentials: true,
    isEvalSupported: false, // nada de eval com conteúdo vindo do arquivo
    // Sem os dois, o pdf.js baixa o arquivo inteiro em paralelo (stream), mesmo pedindo partes.
    disableStream: true,
    disableAutoFetch: true,
    rangeChunkSize: 256 * 1024,
  }).promise;
}

/** Abre um PDF já guardado no aparelho (modo offline), sem rede. */
export async function openPdfData(data: ArrayBuffer): Promise<PDFDocumentProxy> {
  const pdfjs = await loadPdfJs();
  return pdfjs.getDocument({ data, isEvalSupported: false }).promise;
}

/** iOS limita o tamanho de cada canvas; acima disso a página sai em branco. */
export const MAX_CANVAS_PIXELS = 16_000_000;
