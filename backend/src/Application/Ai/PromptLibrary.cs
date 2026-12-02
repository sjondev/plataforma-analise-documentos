using System.Collections.Concurrent;
using System.Reflection;
using AnaliseDocumentos.Domain.Analysis;

namespace AnaliseDocumentos.Application.Ai;

/// <summary>Um prompt com a versão gravada junto de cada resultado (ex.: "chat@1").</summary>
public sealed record Prompt(string Name, int Version, string Text)
{
    public string Id => $"{Name}@{Version}";
}

/// <summary>
/// Prompts versionados, guardados como arquivos (Ai/Prompts/nome.vN.md) dentro do assembly.
/// Mudou o texto? Crie um arquivo novo com N+1 e atualize a versão aqui: resultados antigos continuam
/// identificando a versão que os gerou, e o cache não mistura versões.
/// </summary>
public static class PromptLibrary
{
    public static readonly Prompt Safety = Load("common-safety", 1);
    public static readonly Prompt Visual = Load("visual", 1);
    public static readonly Prompt Chat = Load("chat", 1);
    public static readonly Prompt SummarizePart = Load("summarize-part", 1);
    public static readonly Prompt Analysis = Load("analysis", 2);
    public static readonly Prompt Flashcards = Load("flashcards", 1);
    public static readonly Prompt Quiz = Load("quiz", 1);
    public static readonly Prompt Compare = Load("compare", 1);

    private static readonly ConcurrentDictionary<AnalysisMode, string> ModeInstructions = new();

    /// <summary>Sistema = regras de segurança + prompt da tarefa.</summary>
    public static string System(Prompt prompt) => $"{Safety.Text}\n\n{prompt.Text}";

    /// <summary>Prompt de análise: parte comum + instrução do modo escolhido.</summary>
    public static string AnalysisSystem(AnalysisMode mode)
    {
        var instruction = ModeInstructions.GetOrAdd(mode, m =>
        {
            var marker = $"## mode:{m}";
            var start = Analysis.Text.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidOperationException($"Prompt de análise sem o modo {m}.");
            }

            start += marker.Length;
            var end = Analysis.Text.IndexOf("## mode:", start, StringComparison.Ordinal);
            return Analysis.Text[start..(end < 0 ? Analysis.Text.Length : end)].Trim();
        });
        var common = Analysis.Text[..Analysis.Text.IndexOf("## mode:", StringComparison.Ordinal)].Trim();
        return $"{Safety.Text}\n\n{common}\n\n{instruction}";
    }

    private static Prompt Load(string name, int version)
    {
        var resource = $"AnaliseDocumentos.Application.Ai.Prompts.{name}.v{version}.md";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Prompt {resource} não encontrado.");
        using var reader = new StreamReader(stream);
        return new Prompt(name, version, reader.ReadToEnd().Trim());
    }
}
