using System.Diagnostics;
using FluentAssertions;
using oTelIntel.Data;

namespace oTelIntel.Tests.Data;

public class TracedRepositoryTests
{
    public interface IWidgetRepository
    {
        string? GetById(int id);
        void Delete(int id);
    }

    public interface IAsyncWidgetRepository
    {
        Task<string?> GetByIdAsync(int id);
    }

    private sealed class FakeWidgetRepository : IWidgetRepository
    {
        public int? DeletedId { get; private set; }
        public string? GetById(int id) => id == 1 ? "widget" : null;
        public void Delete(int id) => DeletedId = id;
    }

    private sealed class FailingWidgetRepository : IWidgetRepository
    {
        public string? GetById(int id) => throw new InvalidOperationException("db down");
        public void Delete(int id) => throw new InvalidOperationException("db down");
    }

    [Fact]
    public void Wrap_ForwardsArgumentsAndReturnValues()
    {
        var inner = new FakeWidgetRepository();
        var sut = TracedRepository<IWidgetRepository>.Wrap(inner, "sqlite");

        sut.GetById(1).Should().Be("widget");
        sut.Delete(42);

        inner.DeletedId.Should().Be(42);
    }

    [Fact]
    public void Call_CreatesSpanNamedAfterRepositoryAndMethod_WithDbSystem()
    {
        using var spans = new SpanCollector();
        var sut = TracedRepository<IWidgetRepository>.Wrap(new FakeWidgetRepository(), "postgresql");

        sut.GetById(1);

        var span = spans.Single("WidgetRepository.GetById");
        span.GetTagItem("db.system.name").Should().Be("postgresql");
        span.Status.Should().NotBe(ActivityStatusCode.Error);
    }

    [Fact]
    public void Call_WhenRepositoryThrows_RethrowsOriginalExceptionAndMarksSpanAsError()
    {
        using var spans = new SpanCollector();
        var sut = TracedRepository<IWidgetRepository>.Wrap(new FailingWidgetRepository(), "microsoft.sql_server");

        var act = () => sut.Delete(1);

        // The original type, not the TargetInvocationException reflection wraps it in.
        act.Should().Throw<InvalidOperationException>().WithMessage("db down");
        var span = spans.Single("WidgetRepository.Delete");
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.Events.Should().ContainSingle(e => e.Name == "exception");
    }

    [Fact]
    public void Wrap_ForAsyncRepository_Throws()
    {
        var act = () => TracedRepository<IAsyncWidgetRepository>.Wrap(null!, "sqlite");

        act.Should().Throw<NotSupportedException>().WithMessage("*GetByIdAsync*");
    }
}
