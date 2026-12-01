namespace AnaliseDocumentos.Application.Common.Email;

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>Envia e-mails transacionais (confirmação de conta, recuperação de senha).</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
