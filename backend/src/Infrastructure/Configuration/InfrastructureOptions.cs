using System.ComponentModel.DataAnnotations;

namespace AnaliseDocumentos.Infrastructure.Configuration;

/// <summary>Conexões obrigatórias. A aplicação não sobe se alguma faltar (ValidateOnStart).</summary>
public sealed class ConnectionStringsOptions
{
    public const string Section = "ConnectionStrings";

    [Required(ErrorMessage = "ConnectionStrings:SqlServer não configurada.")]
    public string SqlServer { get; set; } = string.Empty;

    [Required(ErrorMessage = "ConnectionStrings:Redis não configurada.")]
    public string Redis { get; set; } = string.Empty;

    [Required(ErrorMessage = "ConnectionStrings:RabbitMq não configurada.")]
    public string RabbitMq { get; set; } = string.Empty;
}

/// <summary>Armazenamento de objetos compatível com S3 (SeaweedFS no desenvolvimento, S3 em produção).</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    [Required(ErrorMessage = "Storage:ServiceUrl não configurada.")]
    [Url]
    public string ServiceUrl { get; set; } = string.Empty;

    [Required(ErrorMessage = "Storage:Bucket não configurado.")]
    public string Bucket { get; set; } = string.Empty;

    [Required(ErrorMessage = "Storage:AccessKey não configurada.")]
    public string AccessKey { get; set; } = string.Empty;

    [Required(ErrorMessage = "Storage:SecretKey não configurada.")]
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>URL usada pelo health check. Vazio = usa ServiceUrl.</summary>
    public string? HealthUrl { get; set; }
}

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>Aplica migrations ao iniciar. Ligado só em desenvolvimento e testes; em produção roda como etapa do deploy.</summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}

/// <summary>Endereços públicos usados para montar links enviados por e-mail.</summary>
public sealed class AppUrlOptions
{
    public const string Section = "App";

    [Required(ErrorMessage = "App:FrontendBaseUrl não configurado.")]
    [Url]
    public string FrontendBaseUrl { get; set; } = string.Empty;
}
