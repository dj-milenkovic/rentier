---
name: csharp-xunit
description: >
  xUnit v3 testing patterns, including data-driven [Theory] tests, fixtures, and
  assertions. Make sure to use this skill when writing or modifying any test class,
  adding [Fact]/[Theory] tests, organizing fixtures or traits, or choosing how to
  parameterize test data — alongside the rentier-unit-tests / rentier-ui-tests /
  rentier-integration-tests skill that matches the layer under test.
---

# XUnit Best Practices

Apply these practices when writing xUnit tests. Rentier uses **xUnit v3 +
FluentAssertions + NSubstitute**; project-wide conventions (naming, layer rules)
live in `.claude/rules/tests.md` and take precedence.

## Project Setup

- Put tests in the existing project for the layer (`.claude/rules/tests.md`); do not add one per project
- Reference Microsoft.NET.Test.Sdk, xunit.v3, and xunit.runner.visualstudio packages
- Create test classes that match the classes being tested (e.g., `CalculatorTests` for `Calculator`)
- Use .NET SDK test commands: `dotnet test` for running tests

## Test Structure

- No test class attributes required (unlike MSTest/NUnit)
- Use fact-based tests with `[Fact]` attribute for simple tests
- Follow the Arrange-Act-Assert (AAA) pattern
- Name tests using the pattern `MethodName_StateUnderTest_ExpectedBehavior`
- Use constructor for setup and `IDisposable.Dispose()` for teardown; async setup uses
  `IAsyncLifetime`, whose methods return `ValueTask` in xUnit v3
- Pass `TestContext.Current.CancellationToken` to every async call that takes a token
- Use `IClassFixture<T>` for shared context between tests in a class
- Use `ICollectionFixture<T>` for shared context between multiple test classes

## Standard Tests

- Keep tests focused on a single behavior
- Avoid testing multiple behaviors in one test method
- Use clear assertions that express intent
- Include only the assertions needed to verify the test case
- Make tests independent and idempotent (can run in any order)
- Avoid test interdependencies

## Data-Driven Tests

- Use `[Theory]` combined with data source attributes
- Use `[InlineData]` for inline test data
- Use `[MemberData]` for method-based test data
- Use `[ClassData]` for class-based test data
- Create custom data attributes by implementing `DataAttribute`
- Use meaningful parameter names in data-driven tests
- A `decimal` cannot be an attribute argument (`[InlineData(1.5m)]` does not compile): see
  "Financial Precision" in `rentier-unit-tests`

## Assertions

Use FluentAssertions, not `Assert.*`:

- Values: `.Should().Be(expected)`; reference equality: `.Should().BeSameAs(expected)`
- Booleans: `.Should().BeTrue()` / `.BeFalse()`
- Collections: `.Should().ContainSingle(...)`, `.HaveCount(n)`, `.NotContain(...)`
- Strings: `.Should().Contain(...)`, `.MatchRegex(...)`
- Exceptions: `act.Should().Throw<T>()` or `await act.Should().ThrowAsync<T>()`

## Mocking and Isolation

- Use NSubstitute; it is the only mocking library in the repository
- Mock dependencies to isolate units under test
- Use interfaces to facilitate mocking
- Consider using a DI container for complex test setups

## Test Organization

- Group tests by feature or component
- Use `[Trait("Category", "CategoryName")]` for categorization
- Use collection fixtures to group tests with shared dependencies
- Consider output helpers (`ITestOutputHelper`) for test diagnostics
- Skip tests conditionally with `Skip = "reason"` in fact/theory attributes