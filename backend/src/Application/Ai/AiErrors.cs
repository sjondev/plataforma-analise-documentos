using AnaliseDocumentos.Application.Common.Errors;

namespace AnaliseDocumentos.Application.Ai;

public static class AiErrors
{
    public const string NotConfiguredCode = "ai_not_configured";

    public static ServiceUnavailableException NotConfigured()
    {
        var e = new ServiceUnavailableException("A inteligência artificial não está configurada neste servidor. Quem administra precisa informar a chave de API (veja o README).");
        e.Extensions["code"] = NotConfiguredCode;
        return e;
    }

    public static ServiceUnavailableException ProviderUnavailable()
    {
        var e = new ServiceUnavailableException("O serviço de IA não respondeu agora. Tente de novo em alguns minutos.");
        e.Extensions["code"] = "ai_unavailable";
        return e;
    }

    public static ServiceUnavailableException KeyRejected()
    {
        var e = new ServiceUnavailableException("O provedor de IA recusou a chave de API configurada. Confira a chave e o crédito da conta.");
        e.Extensions["code"] = "ai_key_rejected";
        return e;
    }

    public static ServiceUnavailableException SearchUnavailable()
    {
        var e = new ServiceUnavailableException("A busca do documento está fora do ar agora. Tente de novo em alguns minutos.");
        e.Extensions["code"] = "search_unavailable";
        return e;
    }

    public static QuotaExceededException QuotaExceeded(decimal limitUsd)
    {
        var e = new QuotaExceededException($"Você atingiu o limite mensal de uso de IA (US$ {limitUsd:0.00}). O limite renova no dia 1º.");
        e.Extensions["code"] = "ai_quota_exceeded";
        return e;
    }
}

/// <summary>Erro temporário do provedor de IA (rede, 429, 5xx): pode ser repetido.</summary>
public sealed class AiTransientException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>O modelo recusou o pedido (política de segurança do provedor).</summary>
public sealed class AiRefusedException(string message) : Exception(message);

/// <summary>O modelo devolveu algo que não segue o formato pedido, mesmo depois de nova tentativa.</summary>
public sealed class AiInvalidOutputException(string message, Exception? inner = null) : Exception(message, inner);
