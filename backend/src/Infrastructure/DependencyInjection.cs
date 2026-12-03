using AnaliseDocumentos.Infrastructure.Audio;
using Amazon.Runtime;
using Amazon.S3;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Infrastructure.Security;
using AnaliseDocumentos.Infrastructure.Storage;
using Microsoft.Extensions.Options;
using AnaliseDocumentos.Application.Common.Email;
using AnaliseDocumentos.Infrastructure.Email;
using Microsoft.AspNetCore.DataProtection;
using AnaliseDocumentos.Infrastructure.Auditing;
using AnaliseDocumentos.Infrastructure.Configuration;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Tudo da API: núcleo + identidade, sessões, e-mail, auditoria e antivírus.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddInfrastructureCore(configuration);
        services.AddOptions<Privacy.RetentionOptions>().Bind(configuration.GetSection(Privacy.RetentionOptions.Section));
        services.AddScoped<Privacy.AccountDataService>();
        services.AddSingleton<Privacy.RetentionService>();
        services.AddHostedService(sp => sp.GetRequiredService<Privacy.RetentionService>());
        return services.AddIdentityServices(configuration);
    }

    /// <summary>Núcleo compartilhado com o worker: banco, armazenamento de arquivos e relógio.</summary>
    public static IServiceCollection AddInfrastructureCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ConnectionStringsOptions>().Bind(configuration.GetSection(ConnectionStringsOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.Section));

        services.AddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("SqlServer"),
                sql =>
                {
                    sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null);
                    sql.MigrationsHistoryTable("__EFMigrationsHistory", "app");
                }));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<IAmazonS3>(sp =>
        {
            var storage = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
            return new AmazonS3Client(
                new BasicAWSCredentials(storage.AccessKey, storage.SecretKey),
                new AmazonS3Config
                {
                    ServiceURL = storage.ServiceUrl,
                    ForcePathStyle = true,
                    AuthenticationRegion = "us-east-1",
                    Timeout = TimeSpan.FromMinutes(5),
                    // Sem checksum em "trailer"/chunked: nem todo S3 compatível (ex.: SeaweedFS) entende esse formato.
                    RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                    ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                });
        });
        services.AddScoped<IObjectStorage, S3ObjectStorage>();
        services.AddSingleton<StorageBucketInitializer>();
        services.AddTextToSpeech(configuration);

        return services;
    }

    private static IServiceCollection AddIdentityServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MalwareScanOptions>().Bind(configuration.GetSection(MalwareScanOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IMalwareScanner, ClamAvScanner>();

        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AppUrlOptions>().Bind(configuration.GetSection(AppUrlOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        services.AddDataProtection()
            .SetApplicationName("AnaliseDocumentos")
            .PersistKeysToDbContext<AppDbContext>();

        services.AddScoped<IAuditLog, AuditLog>();
        services.AddSingleton<AnaliseDocumentos.Application.Export.IPdfExporter, Export.PdfExporter>();
        services.AddScoped<SessionStore>();

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                // Comprimento vale mais que regras de complexidade (recomendação NIST 800-63B).
                options.Password.RequiredLength = 10;
                options.Password.RequiredUniqueChars = 4;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.User.RequireUniqueEmail = true;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.SignIn.RequireConfirmedEmail = true;
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);

        // Link de confirmação de e-mail vale 24 h; link de redefinir senha vale 2 h.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(24));
        services.Configure<PasswordResetTokenProviderOptions>(o =>
        {
            o.Name = PasswordResetTokenProvider.ProviderName;
            o.TokenLifespan = TimeSpan.FromHours(2);
        });

        return services;
    }
}
