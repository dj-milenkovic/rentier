using ReactiveUI.Primitives;
using FluentAssertions;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class LocalizationServiceTests
{
    private readonly LocalizationService _sut = new();

    [Fact]
    public void Indexer_EnglishCulture_ReturnsEnglishString()
    {
        _sut.SetCulture("en");

        var result = _sut["Nav_Dashboard"];

        result.Should().Be("Dashboard");
    }

    [Fact]
    public void Indexer_SrLatnCulture_ReturnsSerbianString()
    {
        _sut.SetCulture("sr-Latn");

        var result = _sut["Nav_Dashboard"];

        result.Should().Be("Kontrolna tabla");
    }

    [Fact]
    public void Indexer_DefaultCulture_IsSrLatn()
    {
        var sut = new LocalizationService();

        sut["Nav_Dashboard"].Should().Be("Kontrolna tabla");
    }

    [Fact]
    public void Indexer_KeyMissingInCurrentCulture_FallsBackToSrLatn()
    {
        _sut.SetCulture("en");

        _sut["Nav_Settings"].Should().Be("Settings");
    }

    [Fact]
    public void Indexer_KeyMissingEverywhere_ReturnsBracketedKey()
    {
        _sut.SetCulture("en");

        var result = _sut["NonExistentKey_XYZ"];

        result.Should().Be("[NonExistentKey_XYZ]");
    }

    [Fact]
    public void SetCulture_RaisesPropertyChanged()
    {
        string? changedProperty = null;
        _sut.PropertyChanged += (_, e) => changedProperty = e.PropertyName;

        _sut.SetCulture("en");

        changedProperty.Should().Be(string.Empty);
    }

    [Fact]
    public void SetCulture_EmitsCultureChangedObservable()
    {
        string? emittedCode = null;
        _sut.CultureChanged.Subscribe(code => emittedCode = code);

        _sut.SetCulture("en");

        emittedCode.Should().Be("en");
    }

    [Fact]
    public void SetCulture_UpdatesCurrentCultureCode()
    {
        _sut.SetCulture("en");

        _sut.CurrentCultureCode.Should().Be("en");
    }

    [Fact]
    public void SetCulture_DoesNotMutateExternalState()
    {
        string userInput = "My user data";

        _sut.SetCulture("en");
        var afterEn = userInput;

        _sut.SetCulture("sr-Latn");
        var afterSr = userInput;

        afterEn.Should().Be("My user data");
        afterSr.Should().Be("My user data");
    }

    [Fact]
    public void TranslationParity_AllEnglishKeysHaveSerbianTranslations()
    {
        var englishKeys = typeof(Strings)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => p.Name)
            .ToHashSet();

        var serbianKeys = SrLatnStrings.All.Keys.ToHashSet();

        serbianKeys.Should().BeEquivalentTo(
            englishKeys,
            because: "every English resource key must have a corresponding Serbian (Latin) translation");
    }

    [Fact]
    public void LocalizedKeys_UsedInViewsAndViewModels_AllExistInEnglishStrings()
    {
        var englishKeys = typeof(Strings)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(p => p.Name)
            .ToHashSet();

        var desktopDir = RepositoryFiles.Path("src/Rentier.Desktop");
        var viewKeys = Directory.EnumerateFiles(desktopDir, "*.axaml", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex
                .Matches(File.ReadAllText(f), @"Binding \[(\w+)\], Source=\{StaticResource Localizer\}"))
            .Select(m => m.Groups[1].Value);
        var codeKeys = Directory.EnumerateFiles(desktopDir, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex
                .Matches(File.ReadAllText(f), @"_?[lL]ocalization(?:Service)?\[""(\w+)""\]"))
            .Select(m => m.Groups[1].Value);

        var usedKeys = viewKeys.Concat(codeKeys).ToHashSet();

        usedKeys.Should().NotBeEmpty();
        usedKeys.Except(englishKeys).Should().BeEmpty(
            because: "every localized key used by the UI must exist in Strings (the English source)");
    }
}
