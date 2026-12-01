using System.Net;
using AnaliseDocumentos.Application.Common.Email;
using FluentValidation;

namespace AnaliseDocumentos.Application.Auth;

/// <summary>Textos dos e-mails de conta. O link aponta para o frontend, que chama a API.</summary>
public static class AccountEmails
{
    public static EmailMessage Confirmation(string to, string name, Uri link) => Build(
        to,
        "Confirme seu e-mail",
        name,
        "Para começar a usar a plataforma, confirme seu e-mail pelo link abaixo. O link vale por 24 horas.",
        "Confirmar e-mail",
        link);

    public static EmailMessage PasswordReset(string to, string name, Uri link) => Build(
        to,
        "Redefinir sua senha",
        name,
        "Recebemos um pedido para redefinir sua senha. O link vale por 2 horas. Se não foi você, ignore este e-mail: sua senha continua a mesma.",
        "Criar nova senha",
        link);

    private static EmailMessage Build(string to, string subject, string name, string text, string action, Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var safeName = WebUtility.HtmlEncode(name);
        var safeLink = WebUtility.HtmlEncode(link.AbsoluteUri);
        var html = $"""
            <p>Olá, {safeName}.</p>
            <p>{WebUtility.HtmlEncode(text)}</p>
            <p><a href="{safeLink}">{WebUtility.HtmlEncode(action)}</a></p>
            <p>Se o botão não funcionar, copie este endereço no navegador:<br>{safeLink}</p>
            """;
        var plain = $"Olá, {name}.\n\n{text}\n\n{action}: {link.AbsoluteUri}\n";
        return new EmailMessage(to, subject, html, plain);
    }
}

public sealed record ConfirmEmailRequest(Guid UserId, string Token);

public sealed record EmailOnlyRequest(string Email);

public sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

public sealed class EmailOnlyRequestValidator : AbstractValidator<EmailOnlyRequest>
{
    public EmailOnlyRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithMessage("Informe o e-mail.")
            .EmailAddress().WithMessage("Informe um e-mail válido.");
    }
}

public sealed class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequest>
{
    public ConfirmEmailRequestValidator()
    {
        RuleFor(r => r.UserId).NotEmpty().WithMessage("Link inválido.");
        RuleFor(r => r.Token).NotEmpty().WithMessage("Link inválido.");
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(r => r.UserId).NotEmpty().WithMessage("Link inválido.");
        RuleFor(r => r.Token).NotEmpty().WithMessage("Link inválido.");
        RuleFor(r => r.NewPassword)
            .MinimumLength(RegisterRequestValidator.MinimumPasswordLength)
            .WithMessage($"A senha precisa ter pelo menos {RegisterRequestValidator.MinimumPasswordLength} caracteres.")
            .MaximumLength(128).WithMessage("A senha pode ter no máximo 128 caracteres.");
    }
}
