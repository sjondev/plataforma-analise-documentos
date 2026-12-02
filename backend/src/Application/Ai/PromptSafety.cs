using System.Text;

namespace AnaliseDocumentos.Application.Ai;

/// <summary>
/// Monta o conteúdo dos documentos como DADO para o modelo. O texto do PDF nunca entra no prompt de sistema
/// e nunca consegue fechar as marcações que o delimitam (os sinais &lt; e &gt; são trocados por equivalentes visuais).
/// </summary>
public static class PromptSafety
{
    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // ‹ e › mantêm a leitura para o modelo, mas não formam marcações.
        return text.Replace('<', '‹').Replace('>', '›');
    }

    public static string Attribute(string? value) => Escape(value).Replace('"', '\'').Replace('\n', ' ');

    public static string Page(int number, string? text, string? note = null)
    {
        var sb = new StringBuilder();
        sb.Append("<pagina numero=\"").Append(number).Append('"');
        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.Append(" observacao=\"").Append(Attribute(note)).Append('"');
        }

        sb.Append(">\n").Append(Escape(text)).Append("\n</pagina>");
        return sb.ToString();
    }
}
