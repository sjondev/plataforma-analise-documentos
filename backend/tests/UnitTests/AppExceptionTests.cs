using AnaliseDocumentos.Application.Common.Errors;

namespace AnaliseDocumentos.UnitTests;

public sealed class AppExceptionTests
{
    [Fact]
    public void Validation_error_keeps_field_messages()
    {
        var ex = new ValidationFailedException(new Dictionary<string, string[]> { ["email"] = ["Formato inválido."] });
        ex.Errors["email"].Should().ContainSingle().Which.Should().Be("Formato inválido.");
        ex.Title.Should().Be("Dados inválidos");
    }
}
