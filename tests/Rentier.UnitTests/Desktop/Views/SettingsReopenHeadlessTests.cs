using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Issue #362: the settings pages are left and reopened the way the shell does it (a fresh view
/// over the same ViewModel), with real ListBox and ComboBox two-way bindings and real handlers over
/// in-memory repositories, so the assertions are about what ends up stored.
/// </summary>
[Trait("Category", "UI")]
public class SettingsReopenHeadlessTests
{
    private sealed class Store
    {
        public readonly TaxpayerProfile Profile =
            new(Guid.NewGuid(), "1234567890123", "Test User", "Test Address", "018", null, null);

        public readonly Mailbox Mailbox =
            Rentier.Domain.Entities.Mailbox.Create("imap.example.com", 993, "user@example.com", new DateOnly(2026, 1, 1));

        public readonly List<Importer> Importers = [];
        public readonly List<Mailbox> Mailboxes = [];

        public bool ProfileFails;
        public bool MailboxesFail;
        public bool ImportersFail;

        public Store()
        {
            Mailboxes.Add(Mailbox);
            Importers.Add(Linked("Alpha"));
            Importers.Add(Linked("Beta"));
        }

        private Importer Linked(string name)
        {
            var importer = Importer.Create(name);
            importer.UpdateDetails(new ImporterDetails(
                name, ReportType.IbkrCsv, Profile.Id, Mailbox.Id, "example.com", "Statement", @".*\.csv", "Notes"));
            return importer;
        }

        public IImporterRepository ImporterRepository()
        {
            var repository = Substitute.For<IImporterRepository>();
            repository.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => ImportersFail
                ? throw new InvalidOperationException("Importers are locked")
                : Task.FromResult<IReadOnlyList<Importer>>(Importers.ToList()));
            repository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Importers.FirstOrDefault(i => i.Id == call.Arg<Guid>())));
            repository.AddAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Importers.Add(call.Arg<Importer>());
                    return Task.CompletedTask;
                });
            repository.DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Importers.RemoveAll(i => i.Id == call.Arg<Guid>());
                    return Task.CompletedTask;
                });
            return repository;
        }

        public ITaxpayerProfileRepository ProfileRepository()
        {
            var repository = Substitute.For<ITaxpayerProfileRepository>();
            repository.GetAsync(Arg.Any<CancellationToken>()).Returns(_ => ProfileFails
                ? throw new InvalidOperationException("Profile is locked")
                : Task.FromResult<TaxpayerProfile?>(Profile));
            return repository;
        }

        public IMailboxRepository MailboxRepository()
        {
            var repository = Substitute.For<IMailboxRepository>();
            repository.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => MailboxesFail
                ? throw new InvalidOperationException("Mailboxes are locked")
                : Task.FromResult<IReadOnlyList<Mailbox>>(Mailboxes.ToList()));
            repository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Mailboxes.FirstOrDefault(m => m.Id == call.Arg<Guid>())));
            repository.AddAsync(Arg.Any<Mailbox>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Mailboxes.Add(call.Arg<Mailbox>());
                    return Task.CompletedTask;
                });
            return repository;
        }

        public ImporterSettingsViewModel ImportersPage()
        {
            var importers = ImporterRepository();
            return new ImporterSettingsViewModel(
                new ImporterSettingsHandlers(
                    new GetImportersQueryHandler(importers, NullLogger<GetImportersQueryHandler>.Instance),
                    new GetTaxpayerProfileQueryHandler(
                        ProfileRepository(), NullLogger<GetTaxpayerProfileQueryHandler>.Instance),
                    new GetMailboxesQueryHandler(MailboxRepository(), NullLogger<GetMailboxesQueryHandler>.Instance),
                    new AddImporterCommandHandler(importers, NullLogger<AddImporterCommandHandler>.Instance),
                    new UpdateImporterCommandHandler(importers, NullLogger<UpdateImporterCommandHandler>.Instance),
                    new DeleteImporterCommandHandler(importers, NullLogger<DeleteImporterCommandHandler>.Instance)),
                DesktopTestDoubles.Confirmation(true),
                ImmediateSequencer.Instance);
        }
    }

    private sealed class Shell : IDisposable
    {
        private readonly ContentControl _host = new();
        private readonly Window _window;
        private readonly object _page;

        public Shell(object page)
        {
            _page = page;
            _window = new Window { Content = _host, Width = 900, Height = 1000 };
            _window.Show();
            Open();
        }

        public void Open()
        {
            _host.Content = _page;
            Pump();
        }

        public void Leave()
        {
            _host.Content = null;
            Pump();
        }

        public void Reopen()
        {
            Leave();
            Open();
        }

        public void Pump()
        {
            _window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        public T Single<T>(Func<T, bool>? predicate = null) where T : Control =>
            _window.GetVisualDescendants().OfType<T>().Single(c => predicate?.Invoke(c) ?? true);

        public bool IsEnabled(System.Windows.Input.ICommand command) =>
            Single<Button>(b => b.Command == command).IsEffectivelyEnabled;

        public void Select(int index)
        {
            Single<ListBox>().SelectedIndex = index;
            Pump();
        }

        public void Dispose() => _window.Close();
    }

    private static async Task RunAsync(Shell shell, ReactiveUI.ReactiveCommand<RxVoid, RxVoid> command)
    {
        await command.Execute().FirstAsync(TestContext.Current.CancellationToken);
        shell.Pump();
    }

    private static void ShouldKeepLinks(Store store) =>
        store.Importers.Should().OnlyContain(i =>
            i.TaxpayerProfileId == store.Profile.Id && i.MailboxId == store.Mailbox.Id);

    [AvaloniaFact]
    public async Task Importers_ReopenedSeveralTimes_SavePreservesStoredLinks()
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        shell.Select(0);

        shell.Reopen();
        shell.Reopen();
        shell.Select(0);
        await RunAsync(shell, vm.SaveCommand);

        vm.SelectedMailbox!.Id.Should().Be(store.Mailbox.Id);
        vm.SelectedProfile!.Id.Should().Be(store.Profile.Id);
        store.Importers.Should().HaveCount(2);
        ShouldKeepLinks(store);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Importers_ReopenWithFailedLookupThenSuccess_BlocksThenSavesWithLinks(bool profileFails)
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        shell.Select(0);
        store.ProfileFails = profileFails;
        store.MailboxesFail = !profileFails;

        shell.Reopen();
        shell.Select(0);

        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        vm.SaveBlockedNotice.Should().NotBeNull();

        store.ProfileFails = false;
        store.MailboxesFail = false;
        shell.Reopen();
        shell.Select(0);

        shell.IsEnabled(vm.SaveCommand).Should().BeTrue();
        vm.SaveBlockedNotice.Should().BeNull();
        await RunAsync(shell, vm.SaveCommand);
        ShouldKeepLinks(store);
    }

    [AvaloniaFact]
    public void Importers_FirstOpenWithFailedLookup_DisablesSaveForSelectedAndNewImporter()
    {
        var store = new Store { MailboxesFail = true };
        var vm = store.ImportersPage();

        using var shell = new Shell(vm);
        shell.Select(0);

        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        shell.Select(-1);
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
    }

    [AvaloniaFact]
    public async Task Importers_ReloadFailsAfterEdit_SavedValueCannotBeRevertedUntilReopen()
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        shell.Select(0);
        vm.DisplayName = "Renamed";
        store.ImportersFail = true;

        await RunAsync(shell, vm.SaveCommand);

        vm.DisplayName.Should().Be("Renamed");
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        shell.Select(1);
        shell.Select(0);
        vm.DisplayName.Should().Be("Alpha");
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();

        store.ImportersFail = false;
        shell.Reopen();
        shell.Select(0);

        vm.DisplayName.Should().Be("Renamed");
        shell.IsEnabled(vm.SaveCommand).Should().BeTrue();
        await RunAsync(shell, vm.SaveCommand);
        store.Importers.Select(i => i.DisplayName).Should().Equal("Renamed", "Beta");
        ShouldKeepLinks(store);
    }

    [AvaloniaFact]
    public async Task Importers_ReloadFailsAfterAdd_NoDuplicateCanBeSaved()
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        vm.DisplayName = "Gamma";
        store.ImportersFail = true;

        await RunAsync(shell, vm.SaveCommand);

        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        await RunAsync(shell, vm.AddNewCommand);
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        store.Importers.Select(i => i.DisplayName).Should().Equal("Alpha", "Beta", "Gamma");
    }

    [AvaloniaFact]
    public async Task Importers_ReloadFailsAfterDelete_SaveStaysDisabledOnStaleItem()
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        shell.Select(0);
        store.ImportersFail = true;

        await RunAsync(shell, vm.DeleteCommand);
        shell.Select(0);

        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        store.Importers.Select(i => i.DisplayName).Should().Equal("Beta");
    }

    [AvaloniaFact]
    public async Task Importers_ReopenWithFailedListAfterSelection_ShowsEmptyFormAndDisablesSave()
    {
        var store = new Store();
        var vm = store.ImportersPage();
        using var shell = new Shell(vm);
        shell.Select(0);
        store.ImportersFail = true;

        shell.Reopen();

        vm.SelectedImporter.Should().BeNull();
        vm.DisplayName.Should().BeEmpty();
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        await RunAsync(shell, vm.AddNewCommand);
        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
    }

    [AvaloniaFact]
    public void Profile_ReopenedWithFailureThenSuccess_TogglesSaveAndNotice()
    {
        var store = new Store();
        var vm = new ProfileSettingsViewModel(
            Substitute.For<ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>>(),
            new GetTaxpayerProfileQueryHandler(
                store.ProfileRepository(), NullLogger<GetTaxpayerProfileQueryHandler>.Instance));
        using var shell = new Shell(vm);

        shell.IsEnabled(vm.SaveCommand).Should().BeTrue();

        store.ProfileFails = true;
        shell.Reopen();

        shell.IsEnabled(vm.SaveCommand).Should().BeFalse();
        vm.HasLoadFailed.Should().BeTrue();
        vm.ErrorMessage.Should().Be("Profile is locked");

        store.ProfileFails = false;
        shell.Reopen();

        shell.IsEnabled(vm.SaveCommand).Should().BeTrue();
        vm.HasLoadFailed.Should().BeFalse();
        vm.ErrorMessage.Should().BeNull();
    }

    private static MailboxSettingsViewModel MailboxesPage(Store store)
    {
        var repository = store.MailboxRepository();
        var credentials = Substitute.For<ICredentialStore>();
        return new MailboxSettingsViewModel(
            new GetMailboxesQueryHandler(repository, NullLogger<GetMailboxesQueryHandler>.Instance),
            new AddMailboxCommandHandler(repository, credentials, TimeProvider.System),
            new UpdateMailboxCommandHandler(repository, credentials),
            Substitute.For<ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>>(),
            ImmediateSequencer.Instance);
    }

    [AvaloniaFact]
    public async Task Mailboxes_ReloadFailsAfterAdd_ImmediateSecondSaveAddsNothing()
    {
        var store = new Store();
        var vm = MailboxesPage(store);
        using var shell = new Shell(vm);
        vm.Host = "imap.example.org";
        vm.Username = "second@example.com";
        store.MailboxesFail = true;

        await RunAsync(shell, vm.SaveCommand);

        vm.ErrorMessage.Should().Be("Mailboxes are locked");
        vm.Username.Should().BeEmpty();
        await RunAsync(shell, vm.SaveCommand);
        store.Mailboxes.Should().HaveCount(2);
    }

    [AvaloniaFact]
    public async Task Mailboxes_ReloadFailsAfterEdit_KeepsTypedValuesAndDoesNotDuplicate()
    {
        var store = new Store();
        var vm = MailboxesPage(store);
        using var shell = new Shell(vm);
        shell.Select(0);
        vm.Username = "renamed@example.com";
        store.MailboxesFail = true;

        await RunAsync(shell, vm.SaveCommand);

        vm.ErrorMessage.Should().Be("Mailboxes are locked");
        vm.Username.Should().Be("renamed@example.com");
        await RunAsync(shell, vm.SaveCommand);
        store.Mailboxes.Should().ContainSingle().Which.Username.Should().Be("renamed@example.com");
    }

    [AvaloniaFact]
    public void Mailboxes_FailedLoadShownInView_Wraps()
    {
        var store = new Store { MailboxesFail = true };
        var vm = MailboxesPage(store);

        using var shell = new Shell(vm);

        shell.Single<TextBlock>(t => t.IsEffectivelyVisible && t.Text == "Mailboxes are locked")
            .TextWrapping.Should().Be(Avalonia.Media.TextWrapping.Wrap);
    }

    [AvaloniaFact]
    public void Holidays_FailedLoadShownInView_Wraps()
    {
        var repository = Substitute.For<IHolidayRepository>();
        repository.GetHolidayConfAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Holidays are locked"));
        var vm = new HolidaySettingsViewModel(
            new GetHolidayConfQueryHandler(
                repository, TimeProvider.System, NullLogger<GetHolidayConfQueryHandler>.Instance),
            Substitute.For<ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<
                FetchHolidaysFromWebCommand, Result<IReadOnlyList<Rentier.Application.DTOs.HolidayEntryDto>, Error>>>(),
            scheduler: ImmediateSequencer.Instance);

        using var shell = new Shell(vm);

        shell.Single<TextBlock>(t => t.IsEffectivelyVisible && t.Text == "Holidays are locked")
            .TextWrapping.Should().Be(Avalonia.Media.TextWrapping.Wrap);
    }
}
