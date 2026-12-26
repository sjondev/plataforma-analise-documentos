using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Domain.Documents;

namespace AnaliseDocumentos.UnitTests;

public sealed class AudioTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Limpeza_junta_palavras_quebradas_e_linhas_mas_mantem_paragrafos()
    {
        var text = AudioText.Clean("A infor-\nmação do  rela-\r\ntório e mais um pouco de texto\ncontinua aqui.\n\nNovo parágrafo do Rio-\nSão Paulo.");
        text.Should().Be("A informação do relatório e mais um pouco de texto continua aqui.\n\nNovo parágrafo do Rio- São Paulo.");
        AudioText.Clean("   \n ").Should().BeEmpty();
        AudioText.Clean(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Valor de R$ 1.500,00 pago.", "Valor de 1500 reais pago.")]
    [InlineData("Custou R$ 2,50 e US$ 1,00.", "Custou 2 reais e 50 centavos e 1 dólar.")]
    [InlineData("Total de R$ 3.000.000,00 no ano.", "Total de 3000000 de reais no ano.")]
    [InlineData("Assinado em 02/12/2026.", "Assinado em 2 de dezembro de 2026.")]
    [InlineData("Desde 01/03/99 até hoje.", "Desde primeiro de março de 1999 até hoje.")]
    [InlineData("Reunião às 14h30 e às 9h.", "Reunião às 14 horas e 30 minutos e às 9 horas.")]
    [InlineData("O Sr. Silva e a Dra. Ana assinaram.", "O senhor Silva e a doutora Ana assinaram.")]
    [InlineData("Conforme o art. 5º, § 2º, nº 10.", "Conforme o artigo 5º, parágrafo 2º, número 10.")]
    [InlineData("Veja as páginas 10-20 e a p. 7.", "Veja as páginas 10 a 20 e a página 7.")]
    [InlineData("CEP 01310-100 e ano 2024-2025.", "CEP 0 1 3 1 0, traço 1 0 0 e ano 2024 a 2025.")]
    [InlineData("Mais em https://www.gov.br/saude/x?y=1 hoje.", "Mais em endereço gov.br hoje.")]
    [InlineData("Como mostrado [12], o efeito cresce [3, 4].", "Como mostrado, o efeito cresce.")]
    [InlineData("Papel, caneta etc. Depois saímos.", "Papel, caneta etcétera. Depois saímos.")]
    [InlineData("Empresa X Ltda. e outras etc. e tal.", "Empresa X limitada e outras etcétera e tal.")]
    [InlineData("No 2024 não muda; a casa. Fim.", "No 2024 não muda; a casa. Fim.")]
    [InlineData("O prazo — de 30 dias — acabou.", "O prazo, de 30 dias, acabou.")]
    public void Escreve_por_extenso_o_que_a_voz_le_mal(string input, string expected) =>
        AudioText.Speakable(input).Should().Be(expected);

    /// <summary>
    /// Voz do servidor: o backend só limpa, e o normalizador do serviço de voz escreve por extenso. O mesmo arquivo é
    /// conferido até a leitura final em docker/tts/teste_leitura.py.
    /// </summary>
    [Fact]
    public void Para_a_voz_do_servidor_o_texto_vai_limpo_e_com_os_numeros_do_documento()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "docker", "tts", "caminho-completo.tsv")))
        {
            folder = folder.Parent;
        }

        folder.Should().NotBeNull();
        var rows = File.ReadAllLines(Path.Combine(folder!.FullName, "docker", "tts", "caminho-completo.tsv"))
            .Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Replace("\\n", "\n", StringComparison.Ordinal).Split('\t')).ToList();

        rows.Should().HaveCountGreaterThan(10);
        foreach (var row in rows)
        {
            AudioText.ForPage(row[0], voiceNormalizes: true).Should().Be(row[1]);
        }
    }

    [Theory]
    [InlineData("Receita de R$ 4,7 milhões.", "Receita de 4,7 milhões de reais.")]
    [InlineData("Receita de R$ 1,2 mi e US$ 3 bilhões.", "Receita de 1,2 milhões de reais e 3 bilhões de dólares.")]
    [InlineData("Investiu R$ 940 mil.", "Investiu 940 mil reais.")]
    [InlineData("Custa R$ 4,5 hoje.", "Custa 4 reais e 50 centavos hoje.")]
    [InlineData("Taxa de R$ 0,385 por kWh.", "Taxa de R$ 0,385 por kWh.")]
    [InlineData("Código R$ 12345678901234567890123.", "Código R$ 12345678901234567890123.")]
    public void Dinheiro_com_escala_ou_formato_estranho_nunca_muda_de_valor(string input, string expected) =>
        AudioText.Speakable(input).Should().Be(expected);

    [Theory]
    [InlineData("R$ 4,7 milhões")]
    [InlineData("art. 487, II")]
    [InlineData("Lei nº 8.245/91")]
    [InlineData("30 (trinta) dias")]
    [InlineData("12 de março de 2026")]
    public void Divisao_em_partes_nunca_separa_valor_artigo_ou_prazo(string together)
    {
        for (var before = 60; before < 130; before++)
        {
            var text = string.Concat(Enumerable.Repeat("ab ", 60))[..before].TrimEnd() + " " + together + " " + string.Concat(Enumerable.Repeat("cd ", 60)).TrimEnd() + ".";
            var parts = AudioText.Split(text, 120).ToList();
            parts.Should().OnlyContain(p => p.Length <= 120);
            parts.Should().ContainSingle(p => p.Contains(together, StringComparison.Ordinal), "o trecho não pode ser cortado");
        }
    }

    [Fact]
    public void Ponto_de_abreviacao_nao_termina_a_parte()
    {
        var text = string.Concat(Enumerable.Repeat("palavra ", 11)) + "conforme o art. 5º, o Sr. Silva e a Dra. Ana assinaram.";
        AudioText.Split(text, 110).Should().OnlyContain(p => !p.EndsWith("art.", StringComparison.Ordinal) && !p.EndsWith("Sr.", StringComparison.Ordinal));
    }

    [Fact]
    public void Pagina_sem_numero_cabecalho_rodape_nem_nota_e_com_pausa_nos_titulos_e_itens()
    {
        var pages = Enumerable.Range(1, 6).Select(n =>
            $"RELATÓRIO ANUAL 2024\nConteúdo da página {n} continua\naqui.\nPágina {n} de 6").ToList();
        var repeated = AudioText.RepeatedEdgeLines(pages.Cast<string?>().ToList());
        AudioText.ForPage(pages[2], null, repeated).Should().Be("Conteúdo da página 3 continua aqui.");

        var blocks = """[{"role":"Heading1","text":"Introdução"},{"role":"Paragraph","text":"Texto do capítulo."},{"role":"Footnote","text":"1 Nota que não deve ser lida."},{"role":"ListItem","text":"• primeiro item\n• segundo item"}]""";
        AudioText.ForPage("ignorado", blocks).Should().Be("Introdução.\n\nTexto do capítulo.\n\nprimeiro item.\n\nsegundo item.");
        AudioText.ForPage("12").Should().BeEmpty("página só com o número não tem o que ler");
    }

    [Fact]
    public void Titulo_sem_pontuacao_vira_paragrafo_mas_linhas_de_coluna_estreita_nao()
    {
        AudioText.ForPage("CONTRATO DE SERVIÇOS\nCláusula 1 - Do objeto\nO contratante e a contratada firmam este contrato de prestação\nde serviços nos termos abaixo, que as partes aceitam.")
            .Should().Be("CONTRATO DE SERVIÇOS.\n\nCláusula 1, Do objeto.\n\nO contratante e a contratada firmam este contrato de prestação de serviços nos termos abaixo, que as partes aceitam.");

        // Coluna estreita: todas as linhas são curtas, nenhuma é título.
        AudioText.ForPage("O documento foi assinado por\nJoão Silva e por Maria\nSouza no mesmo dia.")
            .Should().Be("O documento foi assinado por João Silva e por Maria Souza no mesmo dia.");
    }

    [Fact]
    public void Divide_mantendo_os_paragrafos()
    {
        var parts = AudioText.Split("Primeira frase. Segunda frase.\n\nOutro parágrafo.", 1000).ToList();
        parts.Should().Equal("Primeira frase. Segunda frase.\n\nOutro parágrafo.");
    }

    [Fact]
    public void Divide_no_fim_das_frases_sem_passar_do_limite()
    {
        var sentence = "Esta é uma frase de tamanho médio para o teste.";
        var text = string.Join(' ', Enumerable.Repeat(sentence, 20));
        var parts = AudioText.Split(text, 200).ToList();
        parts.Should().HaveCountGreaterThan(1);
        parts.Should().OnlyContain(p => p.Length <= 200 && p.EndsWith('.'));
        string.Join(' ', parts).Should().Be(text);
    }

    [Fact]
    public void Frase_enorme_e_cortada_entre_palavras()
    {
        var text = string.Join(' ', Enumerable.Repeat("palavra", 100));
        var parts = AudioText.Split(text, 120).ToList();
        parts.Should().OnlyContain(p => p.Length <= 120 && !p.StartsWith(' '));
        parts.SelectMany(p => p.Split(' ')).Should().HaveCount(100).And.OnlyContain(w => w == "palavra");
    }

    [Fact]
    public void Audio_passa_por_fila_geracao_e_pronto_ou_falha_e_nova_tentativa()
    {
        var audio = new DocumentAudio(Guid.NewGuid(), Guid.NewGuid(), 1, 10, "  Capítulo 1 ", "Local", "pt_BR-faber-medium", 1.25, Now);
        audio.Status.Should().Be(AudioStatus.Queued);
        audio.Title.Should().Be("Capítulo 1");

        audio.Start();
        audio.ReportProgress(150);
        audio.ProgressPercent.Should().Be(99, "100% só quando o arquivo estiver guardado");
        audio.Fail(new string('x', 900), Now);
        audio.Status.Should().Be(AudioStatus.Failed);
        audio.FailureReason.Should().HaveLength(500);

        audio.Retry(Now);
        audio.Status.Should().Be(AudioStatus.Queued);
        audio.FailureReason.Should().BeNull();
        audio.Complete("chave.mp3", 1234, 60.5, 900, 2, Now);
        audio.Status.Should().Be(AudioStatus.Ready);
        audio.ProgressPercent.Should().Be(100);
        audio.SkippedPages.Should().Be(2);

        var invalid = () => new DocumentAudio(Guid.NewGuid(), Guid.NewGuid(), 5, 4, null, "Local", "v", 1, Now);
        invalid.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(1, 30, null, "Contrato.mp3")]
    [InlineData(3, 3, null, "Contrato - página 3.mp3")]
    [InlineData(2, 9, null, "Contrato - páginas 2 a 9.mp3")]
    [InlineData(2, 9, "Cap. 1: Introdução?", "Contrato - Cap. 1  Introdução.mp3")]
    public void Nome_do_arquivo_diz_o_que_o_audio_cobre(int start, int end, string? title, string expected)
    {
        var audio = new DocumentAudio(Guid.NewGuid(), Guid.NewGuid(), start, end, title, "Local", "v", 1, Now);
        AudioService.FileName("Contrato", audio, 30).Should().Be(expected);
    }

    [Fact]
    public void Arquivo_fica_junto_dos_derivados_do_documento()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        AudioService.StorageKeyFor("users/abc/documents/def.pdf", id)
            .Should().Be("users/abc/documents/def/audio/11111111222233334444555555555555.mp3");
    }

    [Theory]
    [InlineData("CPF: 493.824.838-70.", "CPF: 4 9 3, 8 2 4, 8 3 8, traço 7 0.")]
    [InlineData("RG 54.955.511-2 emitido", "RG 5 4, 9 5 5, 5 1 1, traço 2 emitido")]
    [InlineData("RG 12.345.678-X.", "RG 1 2, 3 4 5, 6 7 8, traço xis.")]
    [InlineData("CNPJ 12.345.678/0001-95", "CNPJ 1 2, 3 4 5, 6 7 8, barra 0 0 0 1, traço 9 5")]
    [InlineData("CEP 01310-100, São Paulo", "CEP 0 1 3 1 0, traço 1 0 0, São Paulo")]
    [InlineData("portador do CPF nº 49382483870", "portador do CPF número 4 9 3 8 2 4 8 3 8 7 0")]
    public void Numeros_de_documento_sao_lidos_digito_a_digito(string input, string expected) =>
        AudioText.Speakable(input).Should().Be(expected);

    [Theory]
    [InlineData("Valor de R$ 1.500.000,00.", "Valor de 1500000 reais.")]
    [InlineData("Foram 1.500.000 pessoas em 2020-2024.", "Foram 1.500.000 pessoas em 2020 a 2024.")]
    public void Numeros_comuns_continuam_como_numeros(string input, string expected) =>
        AudioText.Speakable(input).Should().Be(expected);
}
