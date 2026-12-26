using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Xml.Linq;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>
/// Faz o papel da Azure (texto em fala) nos testes: confere chave e formato, guarda o SSML recebido e gera a fala de
/// verdade com o Piper do container "tts". Assim o teste passa pelo caminho completo da voz paga sem chave nem custo.
/// </summary>
public sealed class FakeAzureSpeech
{
    public const string Key = "chave-azure-de-teste";

    public ConcurrentQueue<string> Requests { get; } = new();

    internal HttpMessageHandler Handler(Uri piper) => new Responder(this, piper);

    private sealed class Responder(FakeAzureSpeech owner, Uri piper) : HttpMessageHandler
    {
        private static readonly HttpClient Piper = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath != "/cognitiveservices/v1")
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (!request.Headers.TryGetValues("Ocp-Apim-Subscription-Key", out var keys) || keys.Single() != Key)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (!request.Headers.TryGetValues("X-Microsoft-OutputFormat", out var formats) || !formats.Single().EndsWith("mp3", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }

            var ssml = await request.Content!.ReadAsStringAsync(cancellationToken);
            owner.Requests.Enqueue(ssml);
            var text = string.Concat(XDocument.Parse(ssml).Descendants().Where(e => e.Name.LocalName == "prosody").Nodes()
                .Select(n => n is XText t ? t.Value : "\n\n"));
            using var body = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { text, voice = "pt_BR-faber-medium", speed = 1.0 }), System.Text.Encoding.UTF8, "application/json");
            var speech = await Piper.PostAsync(new Uri(piper, "synthesize"), body, cancellationToken);
            var mp3 = await speech.Content.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(mp3) { Headers = { ContentType = new("audio/mpeg") } } };
        }
    }
}
