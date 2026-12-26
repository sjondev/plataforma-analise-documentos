using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>
/// Provedor de IA de teste: o ÚNICO serviço simulado nos testes de integração (sem chave de API aqui).
/// Responde de forma determinística conforme a tarefa e guarda tudo o que recebeu, para os testes conferirem
/// o que a plataforma envia ao modelo (ex.: proteção contra prompt injection). Gasto simulado: 1000 + 200 tokens.
/// </summary>
public sealed class FakeAiChatClient : IChatClient
{
    public ConcurrentQueue<(string System, string User, bool HasImage)> Requests { get; } = new();

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var (system, user, image) = Record(messages);
        string text;
        if (system.Contains("elementos visuais", StringComparison.Ordinal))
        {
            text = """
                {"elements":[{"kind":"Table","title":"Receita por região","explanation":"A tabela mostra a receita de 2024 por região; o Sul tem a maior receita.",
                "facts":["Sul: R$ 120 mil","Norte: R$ 80 mil"],"interpretation":["O Sul concentra a maior parte da receita."],
                "approximateValues":false,"continuesFromPreviousPage":false,
                "table":{"headers":["Região","Receita"],"rows":[["Sul","120"],["Norte","80"],["Leste",""]],"totals":[],"units":["R$ mil"],"keyFindings":["Sul lidera"]}}],
                "unreadableReason":null}
                """;
        }
        else if (system.Contains("flashcards de estudo", StringComparison.Ordinal))
        {
            // Um cartão válido, um com página inexistente (vira null) e um sem resposta (descartado).
            text = user.Contains("assunto inexistente", StringComparison.Ordinal)
                ? """{"cards":[]}"""
                : """
                {"cards":[
                {"front":"Qual região teve a maior receita em 2024?","back":"A região Sul, com R$ 120 mil.","page":2,"topic":"Receita"},
                {"front":"Quais são as metas para 2025?","back":"Expandir no Norte e reduzir custos logísticos.","page":99,"topic":"Metas"},
                {"front":"Cartão sem resposta","back":"","page":1,"topic":"Receita"}]}
                """;
        }
        else if (system.Contains("questionários de estudo", StringComparison.Ordinal))
        {
            // Duas questões válidas e uma com alternativa correta inexistente (descartada).
            text = """
                {"title":"Questionário: receita 2024","questions":[
                {"kind":"MultipleChoice","prompt":"Qual região teve a maior receita?","options":["Norte","Sul","Leste","Oeste"],"correctOption":1,"explanation":"O Sul teve R$ 120 mil [p. 2].","page":2},
                {"kind":"TrueFalse","prompt":"A meta para 2025 é expandir no Norte.","options":["Verdadeiro","Falso"],"correctOption":0,"explanation":"Está nas metas [p. 1].","page":1},
                {"kind":"MultipleChoice","prompt":"Questão inválida","options":["A","B"],"correctOption":7,"explanation":"x","page":1}]}
                """;
        }
        else if (system.Contains("Você compara documentos", StringComparison.Ordinal))
        {
            text = "## Visão geral\n- D1: relatório de receita [D1 p. 1].\n- D2: contrato [D2 p. 1].\n\n## Contradições\nNão encontrei contradições entre os documentos.";
        }
        else if (system.Contains("MATERIAL DE ESTUDO", StringComparison.Ordinal))
        {
            text = "## Visão geral\nO documento trata de receita [p. 1].\n\n## Glossário\n- **Receita**: valor vendido [p. 1].\n\n## Revisão por assunto\n- **P1.** O que é receita?\n\n## Gabarito\n- **P1.** É o valor vendido [p. 1].";
        }
        else if (system.Contains("resume uma parte", StringComparison.Ordinal))
        {
            text = "## Parte\nResumo da parte [p. 1].";
        }
        else
        {
            text = "## Resumo\n- O documento trata de receita por região [p. 1].\n- A tabela mostra o Sul na frente [p. 2].";
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 200 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (_, user, _) = Record(messages);
        var answer = user.Contains("capital da França", StringComparison.Ordinal)
            ? "Não encontrei essa informação nos documentos.\n[[fonte:nao-encontrado]]"
            : "A receita do Sul foi de R$ 120 mil [1]. O documento também fala de metas [2].\n\nConhecimento externo: receitas regionais variam por sazonalidade.\n[[fonte:parcial]]";
        foreach (var piece in Pieces(answer))
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, piece);
        }

        yield return new ChatResponseUpdate
        {
            FinishReason = ChatFinishReason.Stop,
            Contents = [new UsageContent(new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 200 })],
        };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private (string System, string User, bool HasImage) Record(IEnumerable<ChatMessage> messages)
    {
        var list = messages.ToList();
        var system = string.Join("\n", list.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
        var last = list.Last(m => m.Role == ChatRole.User);
        var image = last.Contents.OfType<DataContent>().Any();
        Requests.Enqueue((system, last.Text, image));
        return (system, last.Text, image);
    }

    /// <summary>Quebra em pedaços pequenos, inclusive no meio da marcação final, como um streaming real.</summary>
    private static IEnumerable<string> Pieces(string text)
    {
        for (var i = 0; i < text.Length; i += 7)
        {
            yield return text.Substring(i, Math.Min(7, text.Length - i));
        }
    }
}
