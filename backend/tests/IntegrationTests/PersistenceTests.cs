using AnaliseDocumentos.Domain.Users;
using AnaliseDocumentos.Infrastructure.Identity;
using AnaliseDocumentos.Infrastructure.Persistence;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class PersistenceTests(PlatformFactory factory)
{
    private async Task<Guid> CreateUserAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = $"u{Guid.NewGuid():N}",
            Email = $"{Guid.NewGuid():N}@exemplo.com",
            DisplayName = "Teste",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Migrations_are_applied_on_startup()
    {
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Concurrent_updates_to_a_session_are_detected()
    {
        _ = factory.CreateClient();
        var userId = await CreateUserAsync();
        var now = DateTimeOffset.UtcNow;
        var session = new UserSession(userId, now, TimeSpan.FromDays(7), "Safari iPhone");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.UserSessions.Add(session);
            await db.SaveChangesAsync();
        }

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<AppDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<AppDbContext>();
        var a = await dbA.UserSessions.SingleAsync(s => s.Id == session.Id);
        var b = await dbB.UserSessions.SingleAsync(s => s.Id == session.Id);

        a.Touch(now.AddMinutes(1));
        await dbA.SaveChangesAsync();

        b.Revoke(now.AddMinutes(2));
        var act = () => dbB.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}
