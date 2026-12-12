using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Posters.Providers;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Posters;

public sealed class OverlayCacheKeyCultureTests : IDisposable
{
    private const string Layout = """[{"type":"multi_audio","xPct":0.05,"yPct":0.05,"widthPct":0.3,"heightPct":0.1}]""";
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private static readonly Guid ItemId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly DateTime SourceWrittenAt = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-overlay-culture-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;

    public OverlayCacheKeyCultureTests()
    {
        Directory.CreateDirectory(_root);
        _source = Path.Combine(_root, "poster.png");
        File.WriteAllBytes(_source, Convert.FromBase64String(OnePixelPng));
        File.SetLastWriteTimeUtc(_source, SourceWrittenAt);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static OverlayMediaDto Item() => new()
    {
        Id = ItemId,
        MediaType = "Movie",
        Resolution = "4K",
        ContentRating = "PG-13",
        ServerAdminRating = 7.5m,
        ThirdPartyRating1Name = "TMDB",
        ThirdPartyRating1 = 8.25m,
        ThirdPartyRating2Name = "IMDb",
        ThirdPartyRating2 = 6.1m
    };

    private async Task<string> OverlayAddressAsync(CultureInfo culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            return await new LocalImageSharpOverlayProvider(NullLogger<LocalImageSharpOverlayProvider>.Instance)
                .GenerateOverlayAsync(Item(), _source, Layout, _root, TestContext.Current.CancellationToken);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task An_overlay_keeps_the_file_name_it_has_always_had_on_a_server_without_a_language_set()
    {
        (await OverlayAddressAsync(CultureInfo.InvariantCulture))
            .Should().Be($"/api/artwork/custom/{ItemId}_overlay_34c9f80703239ff5.jpg");
    }

    [Theory]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("sv-SE")]
    public async Task An_overlay_has_the_same_file_name_in_every_culture(string culture)
    {
        var invariant = await OverlayAddressAsync(CultureInfo.InvariantCulture);

        (await OverlayAddressAsync(CultureInfo.GetCultureInfo(culture))).Should().Be(invariant);
    }
}
