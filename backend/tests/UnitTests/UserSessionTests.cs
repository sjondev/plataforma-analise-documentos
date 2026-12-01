using AnaliseDocumentos.Domain.Users;

namespace AnaliseDocumentos.UnitTests;

public sealed class UserSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_session_is_active_until_it_expires()
    {
        var session = new UserSession(Guid.NewGuid(), Now, TimeSpan.FromHours(1), "Safari");
        session.IsActive(Now.AddMinutes(59)).Should().BeTrue();
        session.IsActive(Now.AddHours(1)).Should().BeFalse();
    }

    [Fact]
    public void Revoked_session_stays_revoked_at_the_first_time()
    {
        var session = new UserSession(Guid.NewGuid(), Now, TimeSpan.FromHours(1), null);
        session.Revoke(Now.AddMinutes(5));
        session.Revoke(Now.AddMinutes(10));
        session.RevokedAt.Should().Be(Now.AddMinutes(5));
        session.IsActive(Now.AddMinutes(6)).Should().BeFalse();
    }

    [Fact]
    public void Touch_does_not_move_last_seen_backwards_or_revive_a_session()
    {
        var session = new UserSession(Guid.NewGuid(), Now, TimeSpan.FromHours(1), null);
        session.Touch(Now.AddMinutes(10));
        session.Touch(Now.AddMinutes(5));
        session.LastSeenAt.Should().Be(Now.AddMinutes(10));
        session.Revoke(Now.AddMinutes(11));
        session.Touch(Now.AddMinutes(12));
        session.LastSeenAt.Should().Be(Now.AddMinutes(10));
    }

    [Fact]
    public void Long_user_agent_is_truncated_to_column_size()
    {
        var session = new UserSession(Guid.NewGuid(), Now, TimeSpan.FromHours(1), new string('a', 600));
        session.UserAgent!.Length.Should().Be(512);
    }

    [Fact]
    public void Session_requires_user_and_positive_lifetime()
    {
        FluentActions.Invoking(() => new UserSession(Guid.Empty, Now, TimeSpan.FromHours(1), null)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new UserSession(Guid.NewGuid(), Now, TimeSpan.Zero, null)).Should().Throw<ArgumentOutOfRangeException>();
    }
}
