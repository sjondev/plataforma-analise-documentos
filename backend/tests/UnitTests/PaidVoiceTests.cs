using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Infrastructure.Audio;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.UnitTests;

public sealed class PaidVoiceTests
{
    [Fact]
    public void Ssml_escapa_o_texto_pausa_entre_paragrafos_e_converte_a_velocidade()
    {
        var ssml = AzureTextToSpeech.Ssml("Cláusula <5> & multa.\n\nNovo \"parágrafo\".", "pt-BR-FranciscaNeural", 1.25);
        ssml.Should().Contain("xml:lang=\"pt-BR\"")
            .And.Contain("<voice name=\"pt-BR-FranciscaNeural\"><prosody rate=\"+25%\">")
            .And.Contain("Cláusula &lt;5&gt; &amp; multa.<break time=\"700ms\"/>Novo &quot;parágrafo&quot;.");
        System.Xml.Linq.XDocument.Parse(ssml).Should().NotBeNull("o SSML precisa ser XML válido");
        AzureTextToSpeech.Ssml("Texto.", "pt-BR-AntonioNeural", 0.75).Should().Contain("rate=\"-25%\"");
        AzureTextToSpeech.Ssml("Texto.", "pt-BR-AntonioNeural", 1).Should().Contain("rate=\"+0%\"");
    }

    [Fact]
    public async Task Roteador_junta_as_vozes_mantem_a_gratis_como_padrao_e_escolhe_o_provedor_pela_voz()
    {
        var local = new FakeEngine("Local", available: true, new TextToSpeechVoice("pt_BR-faber-medium", "Faber", "pt-BR", true, false));
        var azure = new FakeEngine("Azure", available: true, new TextToSpeechVoice("azure:pt-BR-FranciscaNeural", "Francisca", "pt-BR", false, true));
        var router = new TextToSpeechRouter([local, azure], Options.Create(new TextToSpeechOptions()));

        var status = await router.GetStatusAsync(CancellationToken.None);
        status.Available.Should().BeTrue();
        status.Provider.Should().Be("Local");
        status.Voices.Select(v => v.Id).Should().Equal("pt_BR-faber-medium", "azure:pt-BR-FranciscaNeural");
        status.DefaultVoice!.Id.Should().Be("pt_BR-faber-medium");
        router.ProviderFor("azure:pt-BR-FranciscaNeural").Should().Be("Azure");
        router.ProviderFor("pt_BR-faber-medium").Should().Be("Local");

        await router.SynthesizeAsync("Oi.", "azure:pt-BR-FranciscaNeural", 1, CancellationToken.None);
        azure.Calls.Should().Be(1);
        local.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Sem_a_voz_do_servidor_a_voz_paga_continua_disponivel_mas_nunca_e_padrao_se_houver_gratis()
    {
        var local = new FakeEngine("Local", available: false);
        var azure = new FakeEngine("Azure", available: true, new TextToSpeechVoice("azure:pt-BR-FranciscaNeural", "Francisca", "pt-BR", false, true));
        var status = await new TextToSpeechRouter([local, azure], Options.Create(new TextToSpeechOptions())).GetStatusAsync(CancellationToken.None);
        status.Available.Should().BeTrue();
        status.Voices.Should().ContainSingle(v => v.Id == "azure:pt-BR-FranciscaNeural");

        var none = await new TextToSpeechRouter([local], Options.Create(new TextToSpeechOptions())).GetStatusAsync(CancellationToken.None);
        none.Available.Should().BeFalse();
        none.Reason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Azure_so_liga_com_chave_e_regiao_e_usa_as_vozes_padrao()
    {
        new AzureSpeechOptions().IsConfigured.Should().BeFalse();
        new AzureSpeechOptions { Key = "k" }.IsConfigured.Should().BeFalse();
        var options = new AzureSpeechOptions { Key = "k", Region = "brazilsouth" };
        options.IsConfigured.Should().BeTrue();
        options.EndpointUri().Should().Be(new Uri("https://brazilsouth.tts.speech.microsoft.com/"));
        options.EffectiveVoices.Should().Contain("pt-BR-FranciscaNeural");
        TextToSpeechProviders.IsOnline("Azure").Should().BeTrue();
        TextToSpeechProviders.IsOnline("Http").Should().BeTrue();
        TextToSpeechProviders.IsOnline("Local").Should().BeFalse();
    }

    private sealed class FakeEngine(string provider, bool available, params TextToSpeechVoice[] voices) : ITextToSpeechEngine
    {
        public int Calls { get; private set; }

        public string Provider => provider;

        public bool Owns(string voice) => voices.Any(v => v.Id == voice);

        public Task<TextToSpeechStatus> GetStatusAsync(CancellationToken ct) =>
            Task.FromResult(new TextToSpeechStatus(available, provider, available ? null : "fora do ar", available ? voices : []));

        public Task<SpeechAudio> SynthesizeAsync(string text, string voice, double speed, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new SpeechAudio([1, 2, 3], 1));
        }
    }
}
