using FluentAssertions;
using oTelIntel.Auth;

namespace oTelIntel.Tests.Auth;

public class LoginThrottleTests
{
    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private const string Key = "203.0.113.7";

    [Fact]
    public void IsBlocked_ForUnknownKey_ReturnsFalse()
    {
        var sut = new LoginThrottle();

        sut.IsBlocked(Key).Should().BeFalse();
    }

    [Fact]
    public void IsBlocked_AfterFiveFailures_ReturnsTrue()
    {
        var sut = new LoginThrottle();

        for (var i = 0; i < 5; i++) sut.RecordFailure(Key);

        sut.IsBlocked(Key).Should().BeTrue();
    }

    [Fact]
    public void IsBlocked_AfterFourFailures_ReturnsFalse()
    {
        var sut = new LoginThrottle();

        for (var i = 0; i < 4; i++) sut.RecordFailure(Key);

        sut.IsBlocked(Key).Should().BeFalse();
    }

    [Fact]
    public void IsBlocked_AfterBlockWindowElapses_ReturnsFalse()
    {
        var time = new TestTimeProvider();
        var sut = new LoginThrottle(time);

        for (var i = 0; i < 5; i++) sut.RecordFailure(Key);
        sut.IsBlocked(Key).Should().BeTrue();

        time.Now = time.Now.AddMinutes(2); // past the 1-minute block

        sut.IsBlocked(Key).Should().BeFalse();
    }

    [Fact]
    public void Reset_ClearsAccumulatedFailures()
    {
        var sut = new LoginThrottle();

        for (var i = 0; i < 4; i++) sut.RecordFailure(Key);
        sut.Reset(Key);
        for (var i = 0; i < 4; i++) sut.RecordFailure(Key);

        sut.IsBlocked(Key).Should().BeFalse();
    }
}
