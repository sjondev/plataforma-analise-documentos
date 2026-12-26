"""Confere o que a voz vai ler (texto normalizado) em trechos que já mudaram o sentido de contratos e leis.

Roda só com a biblioteca padrão: python3 docker/tts/teste_leitura.py
"""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "voz-cadu" / "src"))
from nvs.text import normalize  # noqa: E402


class Leitura(unittest.TestCase):
    def leia(self, texto: str) -> str:
        return normalize(texto).lower()

    def test_codigos_longos_digito_a_digito(self):
        self.assertIn("um dois três quatro", self.leia("Protocolo 1234567890123456."))

    def test_fracoes_nao_viram_data(self):
        self.assertIn("metade do valor", self.leia("Pagará 1/2 do valor."))
        self.assertIn("três quartos da dívida", self.leia("Pagará 3/4 da dívida."))
        for texto, errado in [("acréscimo de 1/3 (um terço)", "março"), ("maioria de 3/5", "de maio")]:
            lido = self.leia(texto)
            self.assertNotIn(errado, lido, lido)
        self.assertEqual(self.leia("acréscimo de 1/3 (um terço)").count("terço"), 1)

    def test_datas_continuam_datas(self):
        self.assertIn("março", self.leia("de 1/3 a 15/3"))
        self.assertIn("fevereiro", self.leia("dia 1/2"))

    def test_sinal_negativo(self):
        self.assertIn("menos três vírgula cinco por cento", self.leia("Variação de -3,5%."))

    def test_horas(self):
        self.assertIn("quatorze horas e trinta minutos", self.leia("Às 14:30."))

    def test_genero(self):
        self.assertIn("duas casas", self.leia("2 casas"))
        self.assertNotIn("dois", self.leia("2 (duas) testemunhas"))

    def test_caminho_completo_do_app(self):
        """O que o backend envia (2ª coluna) vira a leitura certa (3ª). A 1ª -> 2ª é conferida no teste do backend."""
        for linha in (Path(__file__).parent / "caminho-completo.tsv").read_text(encoding="utf-8").splitlines():
            if linha and not linha.startswith("#"):
                _, enviado, leitura = linha.split("\t")
                with self.subTest(enviado=enviado):
                    lido = " ".join(normalize(p) for p in enviado.replace("\\n", "\n").split("\n\n"))
                    self.assertEqual(lido, leitura)


if __name__ == "__main__":
    unittest.main()
