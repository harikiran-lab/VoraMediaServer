using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class LiveTvNavVisibilityTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public LiveTvNavVisibilityTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private sealed record Sources(Guid TvId, Guid RadioId);

    private async Task<Sources> SeedSourcesAsync()
    {
        var put = await ClientFor(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true)
            .PutAsJsonAsync("/api/settings/features", new UpdateFeatureFlagsRequest(), TestContext.Current.CancellationToken);
        put.EnsureSuccessStatusCode();

        var tv = new IptvPlaylist { Id = Guid.NewGuid(), Name = "TV " + Guid.NewGuid().ToString("N")[..6], M3uUrl = "https://iptv.example.com/tv.m3u", DefaultChannelKind = IptvChannelKind.Tv };
        tv.Channels.Add(new IptvChannel { ExternalChannelId = "news", Name = "News", StreamUrl = "https://iptv.example.com/news.m3u8", PlaylistId = tv.Id, Kind = IptvChannelKind.Tv });
        var radio = new IptvPlaylist { Id = Guid.NewGuid(), Name = "Radio " + Guid.NewGuid().ToString("N")[..6], M3uUrl = "https://iptv.example.com/radio.m3u", DefaultChannelKind = IptvChannelKind.Radio };
        radio.Channels.Add(new IptvChannel { ExternalChannelId = "jazz", Name = "Jazz", StreamUrl = "https://iptv.example.com/jazz.mp3", PlaylistId = radio.Id, Kind = IptvChannelKind.Radio });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.AddRange(tv, radio);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Sources(tv.Id, radio.Id);
    }

    private async Task<(Guid AccountId, Guid ProfileId)> SeedViewerAsync(List<Guid> accountPlaylists, List<Guid>? profilePlaylists = null)
    {
        var account = new User { Id = Guid.NewGuid(), Email = $"nav-{Guid.NewGuid():N}@example.com", DisplayName = "Viewer", HasAllIptvAccess = false, AllowedIptvPlaylistIds = accountPlaylists };
        var profile = new UserProfile
        {
            Id = Guid.NewGuid(),
            Name = "Viewer",
            UserId = account.Id,
            HasAllIptvAccess = profilePlaylists is null,
            AllowedIptvPlaylistIds = profilePlaylists ?? new List<Guid>()
        };

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.AddRange(account, profile);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (account.Id, profile.Id);
    }

    private HttpClient ClientFor(Guid accountId, Guid profileId, bool isAdmin = false)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId, isAdmin));
        return client;
    }

    private async Task<FeatureFlagsVM> FlagsAsync(Guid accountId, Guid profileId, bool isAdmin = false) =>
        (await ClientFor(accountId, profileId, isAdmin).GetFromJsonAsync<FeatureFlagsVM>("/api/server/features", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task An_account_with_no_channels_sees_neither_live_tv_nor_radio()
    {
        await SeedSourcesAsync();
        var (accountId, profileId) = await SeedViewerAsync(new List<Guid>());

        var flags = await FlagsAsync(accountId, profileId);

        flags.LiveTv.Should().BeFalse();
        flags.InternetRadio.Should().BeFalse();
        flags.LiveTvEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task An_account_with_only_radio_sees_radio_but_not_live_tv()
    {
        var sources = await SeedSourcesAsync();
        var (accountId, profileId) = await SeedViewerAsync(new List<Guid> { sources.RadioId });

        var flags = await FlagsAsync(accountId, profileId);

        flags.LiveTv.Should().BeFalse();
        flags.InternetRadio.Should().BeTrue();
    }

    [Fact]
    public async Task A_profile_limited_to_no_channels_loses_live_tv_its_account_has()
    {
        var sources = await SeedSourcesAsync();
        var (accountId, profileId) = await SeedViewerAsync(new List<Guid> { sources.TvId, sources.RadioId }, new List<Guid>());

        var flags = await FlagsAsync(accountId, profileId);

        flags.LiveTv.Should().BeFalse();
        flags.InternetRadio.Should().BeFalse();
    }

    [Fact]
    public async Task An_account_with_a_tv_playlist_sees_live_tv()
    {
        var sources = await SeedSourcesAsync();
        var (accountId, profileId) = await SeedViewerAsync(new List<Guid> { sources.TvId });

        var flags = await FlagsAsync(accountId, profileId);

        flags.LiveTv.Should().BeTrue();
        flags.InternetRadio.Should().BeFalse();
    }

    [Fact]
    public async Task A_server_admin_sees_the_server_wide_flags()
    {
        await SeedSourcesAsync();

        var flags = await FlagsAsync(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true);

        flags.LiveTv.Should().BeTrue();
        flags.InternetRadio.Should().BeTrue();
    }
}
