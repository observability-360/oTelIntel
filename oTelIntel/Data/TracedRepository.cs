using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace oTelIntel.Data;

/// <summary>
/// Wraps a repository so every call gets a span named <c>{Repository}.{Method}</c>, e.g.
/// <c>RepoRepository.GetById</c>. One wrapper covers every repository and provider, instead of a
/// hand-written span in each of the ~110 Dapper methods. Exceptions are recorded on the span and
/// re-thrown unchanged, so callers see exactly what they saw before.
/// </summary>
public class TracedRepository<T> : DispatchProxy where T : class
{
    private T _inner = null!;
    private string _spanPrefix = null!;
    private string _dbSystem = null!;

    /// <summary>The wrapped repository, so tests can check which provider was selected.</summary>
    public T Inner => _inner;

    /// <param name="dbSystem">
    /// OpenTelemetry <c>db.system.name</c> value: <c>sqlite</c>, <c>microsoft.sql_server</c> or <c>postgresql</c>.
    /// </param>
    public static T Wrap(T inner, string dbSystem)
    {
        if (!typeof(T).IsInterface)
            throw new ArgumentException($"{typeof(T).Name} must be an interface to be traced.");

        // The span ends when the method returns. For an async method that is before the work
        // finishes, so its span would be wrong. Refuse rather than record misleading timings.
        var asyncMethod = typeof(T).GetMethods().FirstOrDefault(m =>
            typeof(Task).IsAssignableFrom(m.ReturnType) || m.ReturnType.Name.StartsWith("ValueTask", StringComparison.Ordinal));
        if (asyncMethod is not null)
            throw new NotSupportedException(
                $"{typeof(T).Name}.{asyncMethod.Name} is async; {nameof(TracedRepository<T>)} only traces synchronous repositories.");

        var proxy = Create<T, TracedRepository<T>>();
        var traced = (TracedRepository<T>)(object)proxy;
        traced._inner = inner;
        traced._spanPrefix = typeof(T).Name.StartsWith('I') ? typeof(T).Name[1..] : typeof(T).Name;
        traced._dbSystem = dbSystem;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        using var activity = Telemetry.Source.StartActivity($"{_spanPrefix}.{targetMethod.Name}");
        activity?.SetTag("db.system.name", _dbSystem);
        try
        {
            return targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            activity.RecordFailure(ex.InnerException);
            // Re-throw the repository's own exception with its original stack trace, not the
            // reflection wrapper, so callers' catch blocks behave as before.
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw; // Unreachable: Throw() always throws.
        }
    }
}
