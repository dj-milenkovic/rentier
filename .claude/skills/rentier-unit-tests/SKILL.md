---
name: rentier-unit-tests
description: >
  Write pure unit tests for Rentier — fast, in-process, no I/O. Use this skill whenever
  adding or changing Domain code (entities, value objects, domain services, status machines),
  Application CQRS handlers (commands, queries, their handlers), or fixing any business-logic
  bug. If new domain logic or a handler is written without a test, proactively bring in this
  skill. Also use it when asked "what tests do I need for this class?" for anything in
  Rentier.Domain or Rentier.Application.
---

# Rentier Unit Tests

Unit tests are the cheapest, most reliable tests in the project. They run in milliseconds,
require no database, and cover the business rules that matter most. Write them first.

## Two Kinds of Unit Tests

| Kind | Project | What it tests | Mocks? |
|---|---|---|---|
| **Domain unit** | `Rentier.UnitTests` | Entities, value objects, domain services | Never |
| **Application unit** | `Rentier.UnitTests` | CQRS command/query handlers | Yes — mock the repos |

---

## Domain Unit Tests

### The One Non-Negotiable Rule

**Never use `Substitute.For<>()` in a domain test.** If you reach for a mock, the domain
class has an external dependency it shouldn't. Fix the design instead.

Domain services take already-resolved values (e.g. the exchange rate, looked up by the
Application layer) — construct them in the test, no mock and no async:

```csharp
var result = TaxCalculationService.Calculate(
    new IncomeTaxInput(IncomeType.Dividend, "AAPL", new DateOnly(2024, 1, 15),
        100m, "USD", 15m, "USD"),
    new ExchangeRate(new DateOnly(2024, 1, 15), "USD", 117.21m));
```

### Financial Precision

```csharp
// CORRECT — exact decimal comparison
result.TaxPayableRsd.Should().Be(1758.15m);

// WRONG — never cast to double; loses precision
result.TaxPayableRsd.Should().Be((double)1758.15); // ❌

// CORRECT — DateOnly everywhere
var paymentDate = new DateOnly(2024, 3, 15);

// WRONG — never DateTime in domain tests
var paymentDate = new DateTime(2024, 3, 15); // ❌
```

A `decimal` cannot be an attribute argument, so `[InlineData(100.00m)]` does not compile. Use
`TheoryData<decimal, ...>` with `[MemberData]`, which keeps every value an exact decimal:

```csharp
public static TheoryData<decimal, decimal, decimal> KnownRates => new()
{
    { 100.00m, 108.50m, 10850.00m },
    { 0.01m, 117.4854m, 1.17m },
};

[Theory]
[MemberData(nameof(KnownRates))]
public void Calculate_KnownRate_ReturnsGrossIncomeRsd(decimal amount, decimal rate, decimal expected) { ... }
```

Short literals such as `[InlineData(100.50)]` with a `decimal` parameter also work, because xUnit
converts them. Never declare the parameter `double` and cast it in the test.

### Testing Domain Exceptions

```csharp
// Synchronous throw
var act = () => filing.AdvanceStatus(FilingStatus.Paid);
act.Should().Throw<DomainException>().WithMessage("*Invalid*");

// Synchronous throw from a domain service
var act = () => TaxCalculationService.Calculate(input, rate);
act.Should().Throw<DomainException>().WithMessage("*negative*");

// Async throw (Application handlers)
var act = () => handler.HandleAsync(command, ct);
await act.Should().ThrowAsync<OperationCanceledException>();
```

Use `*keyword*` wildcards — not the full message string. Messages can be reworded;
the intent keyword should not change.

### Status Transition Tests

Every entity with a state machine (e.g. `Filing`: Init → Filed → Paid) needs:
1. A test for each **valid** transition
2. A test for each **invalid** transition

```csharp
public class FilingStatusTransitionTests
{
    [Fact] public void AdvanceStatus_InitToFiled_SetsStatusToFiled() { ... }
    [Fact] public void AdvanceStatus_FiledToPaid_SetsStatusToPaid() { ... }
    [Fact] public void AdvanceStatus_PaidToFiled_ThrowsDomainException() { ... }
    [Fact] public void AdvanceStatus_InitToPaid_ThrowsDomainException() { ... }
}
```

### Namespace

Domain tests use the flat namespace `Rentier.UnitTests`; the folder is not part of it.

---

## Application Unit Tests (CQRS Handlers)

### One Test Class Per Handler

```
AddMailboxCommandHandler  →  AddMailboxCommandHandlerTests
GetFilingsQueryHandler    →  GetFilingsQueryHandlerTests
```

Never combine handlers in one test class.

### Standard Structure

Initialize substitutes in the constructor, not in a setup method.
xUnit constructs a new instance per test — each gets clean substitutes automatically:

```csharp
public class UpdateFilingStatusCommandHandlerTests
{
    private readonly IFilingRepository _repo = Substitute.For<IFilingRepository>();
    private readonly UpdateFilingStatusCommandHandler _handler;

    public UpdateFilingStatusCommandHandlerTests() => _handler = new UpdateFilingStatusCommandHandler(_repo);
}
```

### What to Test Per Handler

1. **Happy path** — valid input, correct output, repo called with right args
2. **Not-found / empty** — entity missing → `Result.Failure` or empty collection
3. **Validation failure** — invalid command data (if the handler validates)
4. **Repository interaction** — `Received(1)` on the calls that matter
5. **Error propagation** — repo returns failure → handler passes it through

```csharp
[Fact]
public async Task HandleAsync_FilingExists_ReturnsSuccess()
{
    var filing = MakeFiling();
    _repo.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);

    var result = await _handler.HandleAsync(
        new UpdateFilingStatusCommand(filing.Id, FilingStatus.Filed), TestContext.Current.CancellationToken);

    result.IsSuccess.Should().BeTrue();
}

[Fact]
public async Task HandleAsync_FilingNotFound_ReturnsNotFoundError()
{
    var result = await _handler.HandleAsync(
        new UpdateFilingStatusCommand(Guid.NewGuid(), FilingStatus.Filed), TestContext.Current.CancellationToken);

    result.Error.Code.Should().Be(ErrorCodes.NOT_FOUND);
}
```

Deletes are idempotent: `DeleteFilingCommandHandler` returns success for an id that does not exist.

### Async Rules

Every test that awaits is `async Task`. Always pass `TestContext.Current.CancellationToken`, so a
cancelled test run stops the call:

```csharp
// CORRECT
var result = await _handler.HandleAsync(command, TestContext.Current.CancellationToken);

// WRONG — the call cannot be cancelled
var result = await _handler.HandleAsync(command); // ❌
```

### Result<T, Error> — Both Branches

Always test success and failure paths:

```csharp
result.IsSuccess.Should().BeTrue();
result.Value.Should().Be(expectedValue);
// and (`Result` has no `IsFailure`; `Value` throws on a failure, `Error` on a success)
result.IsSuccess.Should().BeFalse();
result.Error.Code.Should().Be("EXPECTED_ERROR_CODE");
```

### DI Smoke Test

When you add a handler, register and resolve it in `DiRegistrationSmokeTests`:

```csharp
services.AddTransient<
    ICommandHandler<MyNewCommand, Result<VoidResult, Error>>,
    MyNewCommandHandler>();

provider.GetRequiredService<ICommandHandler<MyNewCommand, Result<VoidResult, Error>>>()
    .Should().NotBeNull();
```

This proves only that the handler can be built from its ports: the test has its own container and
does not see a registration missing from `CompositionRoot`. `CompositionRootValidationTests` does,
once a type registered by its class injects the handler.

---

## Shared Naming Convention

Both domain and application unit tests use the same pattern:

```
MethodName_StateUnderTest_ExpectedBehavior
```

| Layer | Examples |
|---|---|
| Domain | `Calculate_ZeroDaysLate_ReturnsZero` |
| Domain | `AdvanceStatus_PaidToFiled_ThrowsDomainException` |
| Application | `HandleAsync_FilingNotFound_ReturnsFailure` |
| Application | `HandleAsync_ValidCommand_PersistsFilingWithCorrectStatus` |

---

## Parametric Tests

Use `[Theory]` + `[InlineData]` for boundary values and equivalent partitions:

```csharp
[Theory]
[InlineData("")]
[InlineData("   ")]
public void Constructor_BlankHost_ThrowsDomainException(string host)
{
    var act = () => new Mailbox(Guid.NewGuid(), host, 993, "user", MailboxCursor.NeverSynced.Instance);

    act.Should().Throw<DomainException>();
}
```

Use `[MemberData]` when data involves complex objects.

---

## Anti-Patterns to Avoid

| Anti-pattern | Fix |
|---|---|
| `Substitute.For<IRepo>()` in a domain test | Domain is pure — no repos |
| `new DateTime(...)` for dates | `new DateOnly(y, m, d)` |
| `(double)result.Amount` | Compare `decimal` directly |
| `double` test parameters for money | `decimal` parameters, fed by `TheoryData<decimal, ...>` |
| Catching `DomainException` in `try/catch` | Use `.Should().Throw<DomainException>()` |
| Omitting the token, or `CancellationToken.None`, in handler calls | `TestContext.Current.CancellationToken` |
| Multiple behaviors in one `[Fact]` | One behavior per test |
