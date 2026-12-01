using System.Globalization;
using AnaliseDocumentos.Workers.Processing;
using Serilog;
using Serilog.Formatting.Compact;

// Processo separado da API que consome a fila de processamento de documentos.
// Roda sem acesso à internet, sem root e com limite de CPU/memória (ver docker-compose.yml).
Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateBootstrapLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddSerilog((services, logger) =>
    {
        logger.ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "AnaliseDocumentos.Workers");
        if (builder.Environment.IsDevelopment())
        {
            logger.WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);
        }
        else
        {
            logger.WriteTo.Console(new RenderedCompactJsonFormatter());
        }
    });

    builder.Services.AddDocumentWorker(builder.Configuration);

    var host = builder.Build();
    await host.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "O worker parou por um erro na inicialização");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
