using FluentValidation;

namespace AnaliseDocumentos.Application.Auth;

public sealed record RegisterRequest(string Email, string Password, string DisplayName);

public sealed record LoginRequest(string Email, string Password, bool RememberMe);

public sealed record AppLoginRequest(string Email, string Password);

public sealed record AppRefreshRequest(string RefreshToken);

public sealed record CurrentUserResponse(Guid Id, string Email, string DisplayName, IReadOnlyList<string> Roles);

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public const int MinimumPasswordLength = 10;

    public RegisterRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithMessage("Informe o e-mail.")
            .MaximumLength(256).WithMessage("O e-mail pode ter no máximo 256 caracteres.")
            .EmailAddress().WithMessage("Informe um e-mail válido.");
        RuleFor(r => r.Password).NotEmpty().WithMessage("Informe a senha.")
            .MinimumLength(MinimumPasswordLength).WithMessage($"A senha precisa ter pelo menos {MinimumPasswordLength} caracteres.")
            .MaximumLength(128).WithMessage("A senha pode ter no máximo 128 caracteres.");
        RuleFor(r => r.DisplayName).NotEmpty().WithMessage("Informe seu nome.")
            .MaximumLength(100).WithMessage("O nome pode ter no máximo 100 caracteres.");
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithMessage("Informe o e-mail.").MaximumLength(256);
        RuleFor(r => r.Password).NotEmpty().WithMessage("Informe a senha.").MaximumLength(128);
    }
}

public sealed class AppLoginRequestValidator : AbstractValidator<AppLoginRequest>
{
    public AppLoginRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithMessage("Informe o e-mail.").MaximumLength(256);
        RuleFor(r => r.Password).NotEmpty().WithMessage("Informe a senha.").MaximumLength(128);
    }
}

public sealed class AppRefreshRequestValidator : AbstractValidator<AppRefreshRequest>
{
    public AppRefreshRequestValidator()
    {
        RuleFor(r => r.RefreshToken).NotEmpty().MaximumLength(200);
    }
}
