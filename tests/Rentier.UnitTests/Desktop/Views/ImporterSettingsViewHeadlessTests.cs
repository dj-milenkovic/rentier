using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
/// Headless UI tests for the attachment regex field of <see cref="ImporterSettingsView"/> (#288):
/// the localized placeholder hint, and a rejected save that shows the error and keeps the input.
/// </summary>
[Trait("Category", "UI")]
public class ImporterSettingsViewHeadlessTests
{
    private static readonly MailboxDto Mailbox = new(Guid.NewGuid(), "imap.example.com", 993, "user@example.com", null, null);

    private static ImporterSettingsViewModel CreateVm(
        ICommandHandler<AddImporterCommand, Result<Guid, Error>> add,
        ILocalizationService localization)
    {
        var getImporters = Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));
        var getProfile = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(null));
        var getMailboxes = Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { Mailbox }.AsReadOnly()));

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
}
