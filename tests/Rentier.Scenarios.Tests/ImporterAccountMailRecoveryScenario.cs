using System.Collections.Concurrent;
using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using MimeKit;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Sync;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// Issue #254: a statement that arrived by email is rejected because the importer expects another
/// account. Real sync service, repositories, parser and handlers; only the IMAP server is faked.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImporterAccountMailRecoveryScenario : IAsyncLifetime
{
    private const string STATEMENT_ACCOUNT = "U***0001";
    private const string WRONG_ACCOUNT = "U0000002";
    private const string RIGHT_ACCOUNT = "U0000001";
    private const string STATEMENT =
        "Account Information,Data,Account," + STATEMENT_ACCOUNT + "\n" +
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-03-01,\"ACME(US0000000001) Cash Dividend\",100.00\n";

    private static readonly UniqueId MESSAGE_UID = new(7);
    private static readonly DateOnly EMAIL_DATE = new(2025, 6, 10);

    private readonly CapturingLoggerProvider _logs = new();
    private readonly ScenarioFixture _fixture = new() { MinimumLogLevel = LogLevel.Trace };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();
        _fixture.Get<ILoggerFactory>().AddProvider(_logs);
        await _fixture.Get<IExchangeRateCacheRepository>()
            .SaveAsync(new ExchangeRate(new DateOnly(2024, 3, 1), "USD", 108.50m), CancellationToken.None);
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task RejectedMailStatement_FixedPinWithoutDeletingReport_ReplayImportsNothing()
    {
        var importerId = await AddMailImporterAsync(WRONG_ACCOUNT);
        await SyncAndProcessAsync(importerId, SyncParameters.Default);
        await FixPinAsync(importerId);

        await SyncAndProcessAsync(importerId, SyncParameters.ReplayFrom(EMAIL_DATE, TestClock.TODAY));

        (await _fixture.Get<IFilingRepository>().GetAllAsync(Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task RejectedMailStatement_FixedPinAndDeletedReport_IncrementalSyncImportsNothing()
    {
        var importerId = await AddMailImporterAsync(WRONG_ACCOUNT);
        await SyncAndProcessAsync(importerId, SyncParameters.Default);
        await FixPinAsync(importerId);
        await DeleteOnlyReportAsync();

        await SyncAndProcessAsync(importerId, SyncParameters.Default);

        (await _fixture.Get<IFilingRepository>().GetAllAsync(Ct)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(SyncMode.ReplayFromDate)]
    [InlineData(SyncMode.FullReplay)]
    public async Task RejectedMailStatement_FixedPinAndDeletedReport_ReplayCreatesFiling(SyncMode mode)
    {
        var importerId = await AddMailImporterAsync(WRONG_ACCOUNT);
        await SyncAndProcessAsync(importerId, SyncParameters.Default);
        await FixPinAsync(importerId);
        await DeleteOnlyReportAsync();

        await SyncAndProcessAsync(importerId, mode == SyncMode.FullReplay
            ? new SyncParameters(SyncMode.FullReplay)
            : SyncParameters.ReplayFrom(EMAIL_DATE, TestClock.TODAY));

        (await _fixture.Get<IFilingRepository>().GetAllAsync(Ct)).Should().ContainSingle()
            .Which.GrossIncomeRsd.Should().Be(10850.00m);
    }

    [Fact]
    public async Task RejectedMailStatement_AllLogLevels_LogNoAccount()
    {
        var importerId = await AddMailImporterAsync(WRONG_ACCOUNT);

        var processed = await SyncAndProcessAsync(importerId, SyncParameters.Default);

        processed.Rejections.Should().ContainSingle()
            .Which.Error.Code.Should().Be(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH);
        _logs.AllText.Should().Contain(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH)
            .And.NotContainAny(STATEMENT_ACCOUNT, WRONG_ACCOUNT, RIGHT_ACCOUNT);
    }

    private async Task<Guid> AddMailImporterAsync(string expectedAccounts)
    {
        await SendAsync<SaveTaxpayerProfileCommand, VoidResult>(
            new SaveTaxpayerProfileCommand("1234567890123", "Test Person", "Test Address 1", "049"));
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        await _fixture.Get<IMailboxRepository>().AddAsync(mailbox, Ct);
        await _fixture.Get<ICredentialStore>()
            .SaveCredentialAsync(CredentialKeys.MailboxPassword(mailbox.Id), "synthetic", Ct);
        var profileId = (await _fixture.Get<ITaxpayerProfileRepository>().GetAsync(Ct))!.Id;
        return await SendAsync<AddImporterCommand, Guid>(new AddImporterCommand(
            "IBKR Mail", ReportType.IbkrCsv, profileId, mailbox.Id,
            "example.com", string.Empty, @".*\.csv", string.Empty, expectedAccounts));
    }

    private async Task FixPinAsync(Guid importerId)
    {
        var importer = (await _fixture.Get<IImporterRepository>().GetByIdAsync(importerId, Ct))!;
        await SendAsync<UpdateImporterCommand, VoidResult>(new UpdateImporterCommand(
            importerId, importer.DisplayName, importer.ReportType, importer.TaxpayerProfileId, importer.MailboxId,
            importer.FromFilter, importer.SubjectFilter, importer.AttachmentRegex, importer.PaymentNotes, RIGHT_ACCOUNT));
    }

    private async Task DeleteOnlyReportAsync()
    {
        var (items, _) = await _fixture.Get<IReportRepository>().GetPagedAsync(null, 0, 10, sortDescending: true, Ct);
        await SendAsync<DeleteReportCommand, VoidResult>(
            new DeleteReportCommand(items.Should().ContainSingle().Subject.Id));
    }

    private async Task<ProcessReportsResult> SyncAndProcessAsync(Guid importerId, SyncParameters parameters)
    {
        var importer = (await _fixture.Get<IImporterRepository>().GetByIdAsync(importerId, Ct))!;
        var mailbox = (await _fixture.Get<IMailboxRepository>().GetByIdAsync(importer.MailboxId!.Value, Ct))!;
        using var client = ImapServerWithStatement();
        var sync = await new FakeServerSyncService(_fixture, client).SyncAsync(mailbox, [importer], parameters, null, Ct);
        sync.Value.Errors.Should().BeEmpty();
        return await SendAsync<ProcessReportsCommand, ProcessReportsResult>(new ProcessReportsCommand());
    }

    private async Task<TValue> SendAsync<TCommand, TValue>(TCommand command)
    {
        var result = await _fixture.Get<ICommandHandler<TCommand, Result<TValue, Error>>>().HandleAsync(command, Ct);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        return result.Value;
    }

    /// <summary>A server holding one message; a search limited to UIDs finds it only when its UID is in range.</summary>
    private static ImapClient ImapServerWithStatement()
    {
        var client = Substitute.For<ImapClient>();
        var inbox = Substitute.For<IMailFolder>();
        client.Inbox.Returns(inbox);
        inbox.UidValidity.Returns(1u);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => Finds(call.Arg<SearchQuery>()!) ? new List<UniqueId> { MESSAGE_UID } : []);
        inbox.GetMessageAsync(MESSAGE_UID, Arg.Any<CancellationToken>()).Returns(_ => StatementMail());
        return client;
    }

    private static bool Finds(SearchQuery query) => query switch
    {
        BinarySearchQuery { Term: SearchTerm.And } and => Finds(and.Left) && Finds(and.Right),
        BinarySearchQuery { Term: SearchTerm.Or } or => Finds(or.Left) || Finds(or.Right),
        UidSearchQuery uids => uids.Uids.Contains(MESSAGE_UID),
        _ => true,
    };

    private static MimeMessage StatementMail()
    {
        var body = new BodyBuilder { TextBody = "body" };
        body.Attachments.Add("statement.csv", Encoding.UTF8.GetBytes(STATEMENT));
        var message = new MimeMessage
        {
            Subject = "Activity Statement",
            Date = new DateTimeOffset(EMAIL_DATE, new TimeOnly(12, 0), TimeSpan.Zero),
            Body = body.ToMessageBody(),
        };
        message.From.Add(MailboxAddress.Parse("statements@example.com"));
        message.Headers.Insert(0, HeaderId.AuthenticationResults,
            "mx.example.net; dkim=pass header.d=example.com; dmarc=pass header.from=example.com");
        return message;
    }

    private sealed class FakeServerSyncService(ScenarioFixture fixture, ImapClient client) : ImapMailboxSyncService(
        fixture.Get<IReportRepository>(), fixture.Get<IMailboxRepository>(), fixture.Get<IImporterRepository>(),
        fixture.Get<ICredentialStore>(), fixture.Get<TimeProvider>(), fixture.Get<ILogger<ImapMailboxSyncService>>())
    {
        protected override ImapClient CreateClient() => client;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public string AllText => string.Join('\n', _entries);

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => _entries.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose() => _entries.Clear();
    }
}
