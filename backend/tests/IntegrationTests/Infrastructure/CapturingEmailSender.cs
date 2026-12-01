using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Common.Email;
using Microsoft.AspNetCore.WebUtilities;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Guarda os e-mails enviados para os testes lerem os links (o SMTP real é testado à parte).</summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> SentTo(string to) =>
        _sent.Where(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Lê userId e token do último link enviado para o endereço.</summary>
    public (Guid UserId, string Token, Uri Link) LastLink(string to, string subject)
    {
        var message = SentTo(to).Last(m => m.Subject == subject);
        var link = new Uri(LinkPattern().Match(message.TextBody).Value);
        var query = QueryHelpers.ParseQuery(link.Query);
        return (Guid.Parse(query["userId"]!), query["token"]!, link);
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();
}
