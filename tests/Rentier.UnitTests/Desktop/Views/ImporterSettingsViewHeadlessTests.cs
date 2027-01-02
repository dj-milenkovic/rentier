using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Headless UI tests for the attachment regex (#288) and expected accounts (#254) fields of
/// <see cref="ImporterSettingsView"/>: localized hints and accessible names, and a rejected save
/// that shows the error and keeps the input.
/// </summary>
[Trait("Category", "UI")]
public class ImporterSettingsViewHeadlessTests
{
    private static readonly MailboxDto Mailbox = new(Guid.NewGuid(), "imap.example.com", 993, "user@example.com", null, null);

    private static ImporterSettingsViewModel CreateVm(
        ICommandHandler<AddImporterCommand, Result<Guid, Error>> add,
        ILocalizationService localization,
        IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>? getImporters = null,
        Result<IReadOnlyList<MailboxDto>, Error>? mailboxes = null)
    {
        if (getImporters is null)
        {
            getImporters = Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>();
            getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
                .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));
        }

        var getProfile = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(null));
        var getMailboxes = Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(mailboxes ?? Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { Mailbox }.AsReadOnly()));

        return new ImporterSettingsViewModel(
            new ImporterSettingsHandlers(
                getImporters, getProfile, getMailboxes, add,
                Substitute.For<ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>>()),
            DesktopTestDoubles.Confirmation(true),
            ImmediateSequencer.Instance,
            localization);
    }

    private static Window Show(ImporterSettingsViewModel vm)
    {
        var window = new Window { Content = new ImporterSettingsView { DataContext = vm }, Width = 900, Height = 1000 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static ILocalizationService UseCulture(string code)
    {
        var localizer = (ILocalizationService)Avalonia.Application.Current!.Resources["Localizer"]!;
        localizer.SetCulture(code);
        return localizer;
    }

    private static AddImporterCommandHandler RealAddHandler() =>
        new(Substitute.For<IImporterRepository>(), NullLogger<AddImporterCommandHandler>.Instance);

    [AvaloniaTheory]
    [InlineData("en", @"Regex for the attachment file name, e.g. .*\.csv")]
    [InlineData("sr-Latn", @"Regex za naziv fajla priloga, npr. .*\.csv")]
    public void ImporterSettingsView_EmptyAttachmentRegex_ShowsLocalizedPlaceholderAndNoValue(string culture, string expected)
    {
        var localizer = UseCulture(culture);
        try
        {
            var window = Show(CreateVm(Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>(), localizer));

            var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == expected);
            box.Text.Should().BeNullOrEmpty();

            window.Close();
        }
        finally
        {
            UseCulture("en");
        }
    }

    [AvaloniaFact]
    public async Task ImporterSettingsView_SaveWithMailboxAndEmptyRegex_ShowsErrorAndKeepsTypedValues()
    {
        var localizer = UseCulture("en");
        var vm = CreateVm(RealAddHandler(), localizer);
        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();
        var window = Show(vm);
        vm.DisplayName = "Typed Name";
        vm.SelectedMailbox = vm.AvailableMailboxes.Single();
        vm.FromFilter = "interactivebrokers.com";
        vm.SubjectFilter = "Typed Subject";
        vm.AttachmentRegex = "";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        texts.Should().Contain(t => t != null && t.StartsWith("Attachment regex must not be empty"));
        var boxTexts = window.GetVisualDescendants().OfType<TextBox>().Select(t => t.Text).ToList();
        boxTexts.Should().Contain(["Typed Name", "interactivebrokers.com", "Typed Subject"]);

        window.Close();
    }

    /// <summary>Shows the view in <paramref name="culture"/> and checks the box with this placeholder.</summary>
    private static void WithExpectedAccountsBox(string culture, string placeholder, Action<TextBox, List<string?>> check)
    {
        var localizer = UseCulture(culture);
        try
        {
            var window = Show(CreateVm(Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>(), localizer));
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == placeholder);
            var visibleTexts = window.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

            check(box, visibleTexts);

            window.Close();
        }
        finally
        {
            UseCulture("en");
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "e.g. U1234567 or U***4567", "Expected IBKR accounts")]
    [InlineData("sr-Latn", "npr. U1234567 ili U***4567", "Očekivani IBKR računi")]
    public void ImporterSettingsView_ExpectedAccountsBox_HasLocalizedAutomationNameMatchingLabel(
        string culture, string placeholder, string label)
    {
        WithExpectedAccountsBox(culture, placeholder, (box, visibleTexts) =>
        {
            AutomationProperties.GetName(box).Should().Be(label);
            visibleTexts.Should().Contain(label);
        });
    }

    [AvaloniaTheory]
    [InlineData("en", "e.g. U1234567 or U***4567", "Rentier compares these with the account in the statement's Account Information section, which the statement must include, and creates no filings if they differ. Enter the full account id, or the form the statement shows when IBKR hides the middle digits, e.g. U***4567. If digits are hidden in the statement or in the id you enter, only the letters and the visible last digits are compared, so another account with the same ones would also be accepted. The check is confirmed only for statements of a single account; in a consolidated statement, an extra account may go unnoticed. Separate several accounts with commas (up to 10). Leave empty to accept any account.")]
    [InlineData("sr-Latn", "npr. U1234567 ili U***4567", "Rentier ih poredi sa računom iz sekcije Account Information, koju izvod mora da sadrži, i ne pravi prijave ako se razlikuju. Unesite punu oznaku računa ili oblik koji izvod prikazuje kada IBKR sakrije srednje cifre, npr. U***4567. Ako su cifre sakrivene u izvodu ili u oznaci koju unesete, porede se samo slova i vidljive poslednje cifre, pa bi bio prihvaćen i drugi račun sa istim slovima i ciframa. Provera je potvrđena samo za izvode jednog računa; u konsolidovanom izvodu dodatni račun može da ostane neprimećen. Više računa odvojite zarezima (najviše 10). Ostavite prazno da biste prihvatili bilo koji račun.")]
    public void ImporterSettingsView_ExpectedAccountsBox_HasLocalizedHelpText(
        string culture, string placeholder, string help)
    {
        WithExpectedAccountsBox(culture, placeholder, (box, visibleTexts) =>
        {
            AutomationProperties.GetHelpText(box).Should().Be(help);
            visibleTexts.Should().Contain(help);
        });
    }

    [AvaloniaFact]
    public async Task ImporterSettingsView_SaveWithInvalidAccount_ShowsErrorAndKeepsTypedValue()
    {
        var vm = CreateVm(RealAddHandler(), UseCulture("en"));
        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();
        var window = Show(vm);
        vm.DisplayName = "Typed Name";
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "e.g. U1234567 or U***4567");
        box.Text = "U0000001, X123";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)
            .Should().Contain("Each IBKR account must be U, F, DU, DF or D followed by 6 to 9 digits, or by asterisks and the last 4 to 8 digits, e.g. U1234567 or U***4567.");
        box.Text.Should().Be("U0000001, X123");

        window.Close();
    }

    [AvaloniaFact]
    public async Task ImporterSettingsView_LongSaveError_WrapsInsteadOfBeingCutOff()
    {
        var vm = CreateVm(RealAddHandler(), UseCulture("en"));
        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();
        var window = Show(vm);
        vm.DisplayName = "Typed Name";
        vm.ExpectedAccountIds = "X123";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == vm.ErrorMessage)
            .TextWrapping.Should().Be(TextWrapping.Wrap);

        window.Close();
    }

    private static void AssertNoticeShownAndSaveDisabled(Window window, ImporterSettingsViewModel vm, string notice)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == notice)
            .TextWrapping.Should().Be(TextWrapping.Wrap);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.SaveCommand)
            .IsEffectivelyEnabled.Should().BeFalse();
    }

    [AvaloniaTheory]
    [InlineData("en", "The taxpayer profile or mailboxes could not be loaded, so importers cannot be saved. Open this page again to retry. If it keeps failing, Settings → Diagnostics has the log.")]
    [InlineData("sr-Latn", "Podaci o profilu ili poštanskom sandučetu nisu mogli da se učitaju, pa uvoznik ne može da se sačuva. Ponovo otvorite ovu stranicu da biste pokušali opet. Ako se greška ponavlja, log je u Podešavanja → Dijagnostika.")]
    public void ImporterSettingsView_MailboxLoadFails_ShowsNoticeAndDisablesSave(string culture, string notice)
    {
        var localizer = UseCulture(culture);
        try
        {
            var vm = CreateVm(
                Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>(), localizer,
                mailboxes: Result<IReadOnlyList<MailboxDto>, Error>.Failure(Error.Infrastructure("Database is locked")));
            using var activation = vm.Activator.Activate();
            Dispatcher.UIThread.RunJobs();

            var window = Show(vm);

            AssertNoticeShownAndSaveDisabled(window, vm, notice);
            window.Close();
        }
        finally
        {
            UseCulture("en");
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "The importer list could not be loaded, so it may be out of date and saving is turned off to protect the stored data. Changes you already saved are kept. Open this page again to retry. If it keeps failing, Settings → Diagnostics has the log.")]
    [InlineData("sr-Latn", "Lista uvoznika nije mogla da se učita, pa je možda zastarela i čuvanje je isključeno da bi se zaštitili sačuvani podaci. Izmene koje ste već sačuvali ostaju sačuvane. Ponovo otvorite ovu stranicu da biste pokušali opet. Ako se greška ponavlja, log je u Podešavanja → Dijagnostika.")]
    public async Task ImporterSettingsView_ReloadAfterSaveFails_ShowsListNoticeAndDisablesSave(string culture, string notice)
    {
        var localizer = UseCulture(culture);
        try
        {
            var getImporters = Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>();
            getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
                .Returns(
                    Result<IReadOnlyList<ImporterDto>, Error>.Success([]),
                    Result<IReadOnlyList<ImporterDto>, Error>.Failure(Error.Infrastructure("Database is locked")));
            var add = Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>();
            add.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
                .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
            var vm = CreateVm(add, localizer, getImporters);
            using var activation = vm.Activator.Activate();
            Dispatcher.UIThread.RunJobs();
            var window = Show(vm);
            vm.DisplayName = "Typed Name";

            await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

            AssertNoticeShownAndSaveDisabled(window, vm, notice);
            window.Close();
        }
        finally
        {
            UseCulture("en");
        }
    }
}
