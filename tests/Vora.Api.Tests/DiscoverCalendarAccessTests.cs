using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings.ViewModels;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class DiscoverCalendarAccessTests : IClassFixture<VoraApiTestFactory>
{
    private const string CalendarProbe = "/api/calendar?startDate=2026-01-01&endDate=2026-01-31";
    private const string DiscoverProbe = "/api/discovery/theater/auto-load";

    private readonly VoraApiTestFactory _factory;

    public DiscoverCalendarAccessTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private async Task TurnEverythingOnAsync()
    {
        using var put = await ClientFor(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true)
            .PutAsJsonAsync("/api/settings/features", new UpdateFeatureFlagsRequest(), TestContext.Current.CancellationToken);
        put.EnsureSuccessStatusCode();
    }

    private HttpClient ClientFor(Guid accountId, Guid profileId, bool isAdmin = false, bool? discover = null, bool? calendar = null)
    {
        var extra = new List<Claim>();
        if (discover is { } d) extra.Add(new Claim("canUseDiscover", d.ToString()));
        if (calendar is { } c) extra.Add(new Claim("canUseReleaseCalendar", c.ToString()));
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId, isAdmin, extraClaims: extra));
        return client;
    }

    private async Task<FeatureFlagsVM> FlagsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<FeatureFlagsVM>("/api/server/features", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task An_account_without_discover_or_the_calendar_is_told_both_are_off()
    {
        await TurnEverythingOnAsync();

        var flags = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid(), discover: false, calendar: false));

        flags.Discover.Should().BeFalse();
        flags.ReleaseCalendar.Should().BeFalse();
        flags.DiscoverEnabled.Should().BeTrue();
        flags.Podcasts.Should().BeTrue();
    }

    [Fact]
    public async Task Taking_only_discover_away_leaves_the_calendar()
    {
        await TurnEverythingOnAsync();
        var admin = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));

        var flags = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid(), discover: false, calendar: true));
        var everyone = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid(), discover: true, calendar: true));

        flags.Discover.Should().BeFalse();
        flags.ReleaseCalendar.Should().BeTrue();
        everyone.Discover.Should().Be(admin.Discover);
        everyone.ReleaseCalendar.Should().BeTrue();
    }

    [Fact]
    public async Task A_token_from_before_the_switch_keeps_both()
    {
        await TurnEverythingOnAsync();
        var admin = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));

        var flags = await FlagsAsync(ClientFor(Guid.NewGuid(), Guid.NewGuid()));

        flags.Discover.Should().Be(admin.Discover);
        flags.ReleaseCalendar.Should().BeTrue();
        using var calendar = await ClientFor(Guid.NewGuid(), Guid.NewGuid()).GetAsync(CalendarProbe, TestContext.Current.CancellationToken);
        calendar.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_discover_and_calendar_routes_refuse_an_account_that_lost_them()
    {
        await TurnEverythingOnAsync();
        var refused = ClientFor(Guid.NewGuid(), Guid.NewGuid(), discover: false, calendar: false);
        var allowed = ClientFor(Guid.NewGuid(), Guid.NewGuid(), discover: true, calendar: true);
        var ct = TestContext.Current.CancellationToken;

        using (var r = await refused.GetAsync(DiscoverProbe, ct)) r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var r = await refused.GetAsync(CalendarProbe, ct)) r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var r = await allowed.GetAsync(DiscoverProbe, ct)) r.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var r = await allowed.GetAsync(CalendarProbe, ct)) r.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_profile_token_carries_the_accounts_choice_and_an_admin_keeps_both()
    {
        var ct = TestContext.Current.CancellationToken;
        var member = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Reviewer", CanUseDiscover = false };
        var memberProfile = new UserProfile { Name = "Reviewer", UserId = member.Id, IsAdmin = true };
        var admin = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Admin", IsAdmin = true, CanUseDiscover = false, CanUseReleaseCalendar = false };
        var adminProfile = new UserProfile { Name = "Admin", UserId = admin.Id, IsAdmin = true };
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
            db.AddRange(member, memberProfile, admin, adminProfile);
            await db.SaveChangesAsync(ct);
        }

        var memberClaims = await ExchangeAsync(member.Id, memberProfile.Id);
        var adminClaims = await ExchangeAsync(admin.Id, adminProfile.Id);

        memberClaims["canUseDiscover"].Should().Be("False");
        memberClaims["canUseReleaseCalendar"].Should().Be("True");
        adminClaims["canUseDiscover"].Should().Be("True");
        adminClaims["canUseReleaseCalendar"].Should().Be("True");
    }

    private async Task<Dictionary<string, string>> ExchangeAsync(Guid accountId, Guid profileId)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueAccountToken(accountId));
        using var response = await client.PostAsJsonAsync($"/api/auth/exchange-profile-token?accountId={accountId}&profileId={profileId}", new { pin = (string?)null }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<Exchanged>(TestContext.Current.CancellationToken);
        return new JwtSecurityTokenHandler().ReadJwtToken(body!.Token).Claims
            .Where(c => c.Type.StartsWith("canUse", StringComparison.Ordinal))
            .ToDictionary(c => c.Type, c => c.Value);
    }

    private sealed record Exchanged(string Token);
}
