---
name: rentier-integration-tests
description: >
  Write integration tests for Rentier.Infrastructure — EF Core repositories, CSV/XML parsers,
  NBS web scrapers, serializers, and external service adapters. Use this skill whenever a
  repository (FilingRepository, ReportRepository, ExchangeRateCacheRepository, etc.), parser
  (IbkrCsvParser), serializer (PpOpoXmlSerializer), or HTTP adapter is added or changed.
  Also use it when fixing a persistence bug, when asked "how do I test this repository?", or
  when verifying EF Core queries, value converters, or migrations work correctly end-to-end
  with a real database. If infrastructure code changes without tests, suggest this skill.
---

# Rentier Integration Tests

Integration tests verify that the code talking to SQLite, CSV files, XML, and external HTTP
services works correctly with real I/O rather than in-memory mocks. They catch FK violations,
value converter bugs, and query logic that EF Core's in-memory provider silently ignores.

## Test Project

All infrastructure integration tests live in `Rentier.Infrastructure.Tests`. Key packages:
- `Microsoft.EntityFrameworkCore.Sqlite` — real SQLite in-memory (the default for all DB tests)
- `Microsoft.EntityFrameworkCore.InMemory` — available but rarely needed (use SQLite instead)
- `NSubstitute` — for ports the adapter depends on, never for `HttpMessageHandler` (use a fake)
- `Verify.XunitV3` — snapshots of whole XML documents and parse results

## Category Trait — Mandatory

Every test class in this project must be tagged so CI can separate it from fast unit tests:

```csharp
[Trait("Category", "Integration")]
public class FilingRepositoryTests { ... }
```

CI runs these with: `dotnet test --filter "Category=Integration"`

---

## Database Setup — The Golden Pattern

Each test gets its **own isolated** `AppDbContext` backed by a fresh in-memory SQLite database.
Never share DB state between tests.

```csharp
private static AppDbContext CreateContext()
{
    var options = new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite("Data Source=:memory:")   // ← NOT UseInMemoryDatabase
        .Options;
    var ctx = new AppDbContext(options);
    ctx.Database.EnsureCreated();            // applies schema; no migrations needed
    return ctx;
}
```

Use `await using var ctx = CreateContext();` (or `using var` for sync tests) to ensure
disposal. Each call creates a fully independent database, so this pattern is only for code
that takes a context directly (raw schema/migration checks).

**Repositories take `IDbContextFactory<AppDbContext>`** and open a new context per call
(issue #222). Every one of those contexts must see the same database, so repository tests
use the kept-open connection pattern below with `TestDbContextFactory`
(`tests/Rentier.Infrastructure.Tests/Persistence/TestDbContextFactory.cs`). A factory over
`Data Source=:memory:` without a kept-open connection would give every call an empty database.

### Why SQLite, Not EF InMemory?

| Feature | SQLite `:memory:` | EF InMemory |
|---|---|---|
| FK constraints | ✅ enforced | ❌ skipped |
| Unique indexes | ✅ enforced | ❌ skipped |
| Value converters (`DateOnly`↔`TEXT`, `decimal`↔`TEXT`) | ✅ runs | ❌ bypassed |
| LINQ-to-SQL translation bugs | ✅ caught | ❌ hidden |

Use EF InMemory only when testing pure change-tracking logic (no SQL semantics needed).

### In-Memory Connection Keep-Alive (Alternative Pattern)

When a test class has many tests and benefits from `IAsyncLifetime`, keep the connection
open to prevent the database from being garbage-collected between test methods:

```csharp
public class FilingRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private AppDbContext _ctx     = null!;   // seeding and asserting only
    private FilingRepository _repo = null!;

    public async ValueTask InitializeAsync()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        await _conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_conn).Options;
        _ctx  = new AppDbContext(options);
        await _ctx.Database.EnsureCreatedAsync();
        _repo = new FilingRepository(new TestDbContextFactory(_conn));
    }

    public async ValueTask DisposeAsync()
    {
        await _ctx.DisposeAsync();
        await _conn.DisposeAsync();
    }
}
```

Use this pattern for every repository test. A unit-of-work test builds
`new EfUnitOfWorkFactory(new TestDbContextFactory(_conn))`; a test of staging behaviour on a
single context uses `FilingRepository.ForUnitOfWork(ctx)`.

---

## Repository Test Coverage

For every public repository method, write three categories:

1. Found / success case, 2. not-found / empty case, 3. constraint / duplicate case (where applicable):

```csharp
[Fact]
public async Task GetByIdAsync_ExistingFiling_ReturnsFiling()
{
    var profile = await SeedProfileAsync();
    var filing = MakeFiling(profile.Id);
    _ctx.Filings.Add(filing);
    await _ctx.SaveChangesAsync(TestContext.Current.CancellationToken);

    var result = await _repo.GetByIdAsync(filing.Id, TestContext.Current.CancellationToken);

    result.Should().NotBeNull();
    result!.Id.Should().Be(filing.Id);
}

[Fact]
public async Task GetByIdAsync_NonExistentId_ReturnsNull()
{
    var result = await _repo.GetByIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

    result.Should().BeNull();
}
```

`MakeFiling` and `SeedProfileAsync` are private helpers of the test class, as in
`FilingRepositoryTests`: a `Filing` is created with `Filing.CreateFromIncome(...)` (it has no public
setters) and needs an existing taxpayer profile (foreign key).

---

## DateOnly and Decimal Round-Trip

Always assert that values survive the EF Core value converter (stored as TEXT in SQLite). Seed, re-query from the database, then assert the exact values:

```csharp
var filing = Filing.CreateFromIncome(
    new FilingInfo(IncomeType.Dividend, "ACME", new DateOnly(2024, 3, 15), 11721.00m, 0m, 1758.15m, 1758.15m),
    profile.Id, new DateOnly(2024, 4, 15), new FilingProvenance(IncomeCurrency: "USD"));
await _repo.AddAsync(filing, ct);

var loaded = await _repo.GetByIdAsync(filing.Id, ct);

loaded!.IncomeDate.Should().Be(new DateOnly(2024, 3, 15));   // DateOnly, not DateTime
loaded.TaxPayableRsd.Should().Be(1758.15m);                   // exact decimal, not approx
```

---

## Parser Tests — Embedded Fixtures

Load test input from embedded resources, not from filesystem paths. Fixture files live in
`Parsers/Fixtures/` and are marked `<EmbeddedResource>` in the `.csproj`:

```csharp
[Fact]
public async Task ParseAsync_HappyPath_ReturnsOneDividend()
{
    await using var stream = typeof(IbkrCsvParserTests).Assembly.GetManifestResourceStream(
        "Rentier.Infrastructure.Tests.Parsers.Fixtures.happy_path.csv")!;
    IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

    var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

    result.Value.Dividends.Should().ContainSingle(d => d.EntityName == "AAPL");
}
```

A bad row does not fail the parse: it is a diagnostic in `result.Value.Errors`, with a code and a
`ParseSeverity` (see `rentier-tax-rules`). Assert that code.

---

## Serializer Tests

For `PpOpoXmlSerializer`, verify structure and key tax amounts:

```csharp
private static readonly XNamespace Ns1 = "http://pid.purs.gov.rs";

[Fact]
public void Serialize_ValidFiling_RootIsTaxDeclaration()
{
    var bytes = new PpOpoXmlSerializer().Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;

    var root = XDocument.Parse(Encoding.UTF8.GetString(bytes)).Root!;

    root.Name.Should().Be(Ns1 + "PodaciPoreskeDeklaracije");
}
```

Whole documents are pinned by `PpOpoXmlSerializerSnapshotTests` (`Verify.XunitV3`). A changed
`*.verified.xml` means a changed tax filing: review it line by line, never accept it blindly.

---

## External HTTP Services — No Real Network

Fake `HttpMessageHandler`, not `HttpClient`. `SendAsync` is protected, so NSubstitute cannot set it up;
use `FakeHttpMessageHandler` (fixed response) or `RecordingHandler` in `ExchangeRates/NbsHttpFakes.cs`
(response per request):

```csharp
var handler = new FakeHttpMessageHandler(html);
var fetcher = new NbsWebScraper(
    new HttpClient(handler), cache, TimeProvider.System, NullLogger<NbsWebScraper>.Instance);
```

**Never** hit real HTTP endpoints in automated tests.

---

## Credential Store Tests

Use `FakeCredentialStore` from `Rentier.Tests.Common`:

```csharp
var store = new FakeCredentialStore();
await store.SaveCredentialAsync("key", "secret", ct);

(await store.GetCredentialAsync("key", ct)).Value.Should().Be("secret");
(await store.GetCredentialAsync("missing", ct)).Error.Code.Should().Be(ErrorCodes.CREDENTIAL_NOT_FOUND);
```

---

## Schema Smoke Test

Add or update this whenever a new entity or migration lands:

```csharp
[Fact]
public void AppDbContext_NewSchema_DoesNotThrow()
{
    var act = () => { using var ctx = CreateContext(); };
    act.Should().NotThrow();
}
```

---

## Naming Convention

```
MethodName_StateUnderTest_ExpectedBehavior
```

Examples:
- `GetByIdAsync_ExistingFiling_ReturnsFiling`
- `SaveAsync_DecimalRateToRsd_PreservesExactValue`
- `ParseAsync_DividendWithoutIsinInDescription_UsesFullDescription`
- `GetRangeAsync_NoRatesForCurrency_ReturnsEmpty`

---

## Anti-Patterns to Avoid

| Anti-pattern | Fix |
|---|---|
| `UseInMemoryDatabase` for repository tests | `UseSqlite("Data Source=:memory:")` |
| Shared DB context between tests | Fresh `CreateContext()` per test (or `IAsyncLifetime`) |
| `DateTime` in date assertions | `new DateOnly(y, m, d)` |
| Missing `[Trait("Category", "Integration")]` | Add it to every class |
| Real HTTP in CI | `FakeHttpMessageHandler` |
| Filesystem paths for fixture files | Embedded resources only |
