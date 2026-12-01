using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.IntegrationTests;

public sealed class StartupValidationTests
{
    private sealed class UnconfiguredFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Production");
    }

    [Fact]
    public void Api_refuses_to_start_without_required_configuration()
    {
        using var factory = new UnconfiguredFactory();
        var act = () => factory.CreateClient();
        var error = act.Should().Throw<AggregateException>().Which;
        var failures = error.InnerExceptions.OfType<OptionsValidationException>().SelectMany(e => e.Failures).ToList();
        failures.Should().Contain(f => f.Contains("ConnectionStrings:SqlServer", StringComparison.Ordinal));
        failures.Should().Contain(f => f.Contains("Storage:SecretKey", StringComparison.Ordinal));
    }
}
