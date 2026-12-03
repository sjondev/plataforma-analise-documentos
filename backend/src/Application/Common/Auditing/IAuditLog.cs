namespace AnaliseDocumentos.Application.Common.Auditing;

/// <summary>Grava eventos de auditoria. Nunca passe senha, token ou conteúdo de documento em <c>details</c>.</summary>
public interface IAuditLog
{
    Task RecordAsync(
        string type,
        Guid? userId,
        string? targetType = null,
        string? targetId = null,
        IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Tipos de evento de auditoria. Valores estáveis: usados em consultas e relatórios.</summary>
public static class AuditEventTypes
{
    public const string UserRegistered = "auth.user_registered";
    public const string LoginSucceeded = "auth.login_succeeded";
    public const string LoginFailed = "auth.login_failed";
    public const string AccountLockedOut = "auth.account_locked_out";
    public const string LoggedOut = "auth.logged_out";
    public const string EmailConfirmed = "auth.email_confirmed";
    public const string PasswordResetRequested = "auth.password_reset_requested";
    public const string PasswordReset = "auth.password_reset";
    public const string DataExported = "privacy.data_exported";
    public const string AccountDeleted = "privacy.account_deleted";
    public const string TermAccepted = "privacy.term_accepted";
}
