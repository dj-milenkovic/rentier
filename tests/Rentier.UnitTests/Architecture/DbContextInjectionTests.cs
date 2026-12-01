using System.Reflection;
using FluentAssertions;
using Xunit;

namespace Rentier.UnitTests.Architecture;

/// <summary>
/// Issue #222: the desktop app resolves most services from the root DI container, which is never
/// disposed and keeps every disposable it creates. A service that takes <c>AppDbContext</c> in a
/// public (DI-usable) constructor therefore pins a context for the whole session and reads stale
/// tracked rows (issue #119). Infrastructure takes <c>IDbContextFactory&lt;AppDbContext&gt;</c> and
/// opens a short-lived context per operation instead. Matching is by type name so this test needs
/// no EF Core or Infrastructure reference.
/// </summary>
public class DbContextInjectionTests
{
    private const string CONTEXT_TYPE_NAME = "AppDbContext";

    /// <summary>
    /// Types allowed to take the context publicly, with the reason. Each owns the context it is
    /// given and is never resolved from DI.
    /// </summary>
    private static readonly HashSet<string> ALLOWED_OWNERS = new(StringComparer.Ordinal)
    {
        // Created only by EfUnitOfWorkFactory, which hands it a fresh context; disposing the
        // unit of work disposes the context.
        "Rentier.Infrastructure.Persistence.EfUnitOfWork",
    };

    [Fact]
    public void Infrastructure_PublicConstructors_MustNotTakeAppDbContext()
    {
        var offenders = FindOffenders(Assembly.Load("Rentier.Infrastructure"));

        offenders.Should().BeEmpty(
            "a DI-resolvable constructor must take IDbContextFactory<AppDbContext>, not {0}: " +
            "the never-disposed root container would keep the context for the whole session (#222)",
            CONTEXT_TYPE_NAME);
    }

    [Fact]
    public void Detector_PublicConstructorTakingAppDbContext_IsReported()
    {
        // Guards the guard: if the scan stops recognising the parameter, this fails.
        var offenders = FindOffenders(typeof(DbContextInjectionTests).Assembly);

        offenders.Should().Contain(o => o.Contains(nameof(ServiceTakingContextSample)));
    }

    [Fact]
    public void Detector_PrivateConstructorTakingAppDbContext_IsNotReported()
    {
        var offenders = FindOffenders(typeof(DbContextInjectionTests).Assembly);

        offenders.Should().NotContain(o => o.Contains(nameof(StagingOnlySample)));
    }

    // Same name as the real context; matched by name only.
    private sealed class AppDbContext;

    private sealed class ServiceTakingContextSample(AppDbContext db)
    {
        public AppDbContext Db { get; } = db;
    }

    private sealed class StagingOnlySample
    {
        private StagingOnlySample(AppDbContext db) => Db = db;

        public AppDbContext Db { get; }

        public static StagingOnlySample Create(AppDbContext db) => new(db);
    }

    private static List<string> FindOffenders(Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => type.Name != CONTEXT_TYPE_NAME)
            .Where(type => !ALLOWED_OWNERS.Contains(type.FullName ?? type.Name))
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .Where(ctor => ctor.GetParameters().Any(p => p.ParameterType.Name == CONTEXT_TYPE_NAME))
                .Select(ctor => $"{type.FullName}({string.Join(", ", ctor.GetParameters().Select(p => p.ParameterType.Name))})"))
            .ToList();
}
