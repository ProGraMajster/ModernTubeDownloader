using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class ReleaseNotesCatalogTests
{
    [Theory]
    [InlineData("pl", "pl", false)]
    [InlineData("en", "en", false)]
    [InlineData("de-DE", "en", true)]
    [InlineData("ja-JP", "en", true)]
    public void InstalledCandidateHasAllFourReviewedOfflineCategories(string requested, string expected, bool fallback)
    {
        var notes = Assert.IsType<InstalledReleaseNotes>(ReleaseNotesCatalog.ForInstalled("1.3.0-candidate.1+build", requested));
        Assert.Equal("1.3.0-candidate.1", notes.Version); Assert.True(notes.IsPrerelease);
        Assert.Equal(expected, notes.Language); Assert.Equal(fallback, notes.IsLanguageFallback);
        Assert.Equal(new[] { "new", "improved", "fixed", "limitations" }, notes.Sections.Select(section => section.Category));
        Assert.All(notes.Sections, section => { Assert.False(string.IsNullOrWhiteSpace(section.Title)); Assert.NotEmpty(section.Items); });
        Assert.Equal("https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.0-candidate.1", notes.OfficialUrl.AbsoluteUri);
    }

    [Theory]
    [InlineData("1.3.0-candidate.2")]
    [InlineData("1.2.1")]
    [InlineData("1.4.2")]
    public void AnotherTagOrAvailableUpdateCannotBorrowInstalledCandidateContent(string otherVersion)
    {
        Assert.False(ReleaseNotesCatalog.Supports(otherVersion));
        Assert.Null(ReleaseNotesCatalog.ForInstalled(otherVersion, "en"));
        Assert.Equal("https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v" + otherVersion,
            ReleaseNotesCatalog.OfficialReleaseUrl(otherVersion)!.AbsoluteUri);
        Assert.Equal(new[] { "1.3.0", "1.3.0-candidate.1", "1.3.1", "1.3.2", "1.4.0", "1.4.1" },
            ReleaseNotesCatalog.AvailableVersions.OrderBy(version => version, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("pl", "pl", false)]
    [InlineData("en", "en", false)]
    [InlineData("ja-JP", "en", true)]
    public void Stable140NotesUseInstalledVersionAndReviewedLanguage(string requested, string expected, bool fallback)
    {
        var notes = Assert.IsType<InstalledReleaseNotes>(ReleaseNotesCatalog.ForInstalled("1.4.0", requested));
        Assert.Equal("1.4.0", notes.Version);
        Assert.False(notes.IsPrerelease);
        Assert.Equal(expected, notes.Language);
        Assert.Equal(fallback, notes.IsLanguageFallback);
        Assert.Equal(new[] { "new", "improved", "fixed", "limitations" }, notes.Sections.Select(section => section.Category));
        Assert.Equal(new[] { 4, 5, 3, 2 }, notes.Sections.Select(section => section.Items.Count));
        Assert.Equal(expected == "pl" ? "Nowości" : "New", notes.Sections[0].Title);
        Assert.Contains(notes.Sections[3].Items, item => item.Contains("#8", StringComparison.Ordinal) && item.Contains("#23", StringComparison.Ordinal));
        Assert.Equal("https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.4.0", notes.OfficialUrl.AbsoluteUri);
    }

    [Theory]
    [InlineData("pl", "Tryb wsparcia", "przerwane przenoszenia")]
    [InlineData("en", "Support Mode", "interrupted Organizer")]
    public void Stable141NotesOfferTheReviewedSupportAndRecoverySteps(string language, string support, string recovery)
    {
        var notes = Assert.IsType<InstalledReleaseNotes>(ReleaseNotesCatalog.ForInstalled("1.4.1", language));
        Assert.False(notes.IsLanguageFallback);
        Assert.Equal(new[] { "new", "improved", "fixed", "limitations" }, notes.Sections.Select(section => section.Category));
        Assert.Contains(notes.Sections[0].Items, line => line.Contains(support, StringComparison.Ordinal));
        Assert.Contains(notes.Sections[0].Items, line => line.Contains(recovery, StringComparison.Ordinal));
        Assert.All(notes.Sections, section => Assert.NotEmpty(section.Items));
    }

    [Theory]
    [InlineData("pl", false)] [InlineData("en", false)] [InlineData("ja-JP", true)]
    public void StableVersionHasItsOwnFourCategoriesAndExactOfficialLink(string language, bool fallback)
    {
        var notes = Assert.IsType<InstalledReleaseNotes>(ReleaseNotesCatalog.ForInstalled("1.3.0+build", language));
        Assert.Equal("1.3.0", notes.Version); Assert.False(notes.IsPrerelease);
        Assert.Equal(fallback, notes.IsLanguageFallback);
        Assert.Equal(new[] { "new", "improved", "fixed", "limitations" }, notes.Sections.Select(section => section.Category));
        Assert.All(notes.Sections, section => Assert.NotEmpty(section.Items));
        Assert.Equal("https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.0", notes.OfficialUrl.AbsoluteUri);
        Assert.Contains(notes.Sections.Single(section => section.Category == "limitations").Items, item => item.Contains("534", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://evil.example/1.3.0")]
    [InlineData("1.3.0/../../other")]
    [InlineData("1.3.0?next=evil")]
    [InlineData("1.3.0#fragment")]
    [InlineData("1.3.0\n")]
    public void OnlyVersionBoundOfficialLinksCanBeConstructed(string version)
    {
        Assert.Null(ReleaseNotesCatalog.OfficialReleaseUrl(version));
        Assert.False(ReleaseNotesCatalog.Supports(version));
    }

    [Theory]
    [InlineData("pl", false)]
    [InlineData("en", false)]
    [InlineData("de-DE", true)]
    [InlineData("ja-JP", true)]
    public void HelpHasSixRealTopicsAndExplicitContentFallback(string language, bool fallback)
    {
        var help = HelpCatalog.ForLanguage(language);
        Assert.Equal(fallback, help.IsLanguageFallback);
        Assert.Equal(new[] { "start", "downloads", "live", "batch", "settings", "diagnostics" }, help.Topics.Select(topic => topic.Id));
        Assert.All(help.Topics, topic => { Assert.False(string.IsNullOrWhiteSpace(topic.Title)); Assert.False(string.IsNullOrWhiteSpace(topic.Body)); });
    }
}
