using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class DvrStopEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public DvrStopEndpointTests(VoraApiTestFactory factory) => _factory = factory;

    private async Task<(Guid SessionId, Guid OwnerAccountId)> SeedRecordingAsync()
    {
        var ownerAccountId = Guid.NewGuid();
        var playlist = new IptvPlaylist { Id = Guid.NewGuid(), Name = "Cable" };
        var channel = new IptvChannel { Id = Guid.NewGuid(), ExternalChannelId = "news", Name = "News", StreamUrl = "https://example.test/news", PlaylistId = playlist.Id };
        var schedule = new IptvRecordingSchedule { Id = Guid.NewGuid(), Title = "Evening News", UserId = ownerAccountId, ProfileId = ownerAccountId, ChannelId = channel.Id };
        var session = new IptvRecordingSession
        {
            Id = Guid.NewGuid(),
            Title = "Evening News",
            Status = IptvRecordingSessionStatus.Recording,
            StartTime = DateTime.UtcNow.AddMinutes(-5),
            EndTime = DateTime.UtcNow.AddMinutes(55),
            ScheduleId = schedule.Id
        };

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.AddRange(playlist, channel, schedule, session);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (session.Id, ownerAccountId);
    }

    private HttpClient ClientFor(Guid accountId, Guid? profileId = null)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId ?? accountId, false));
        return client;
    }

    private async Task<IptvRecordingSessionStatus?> StatusOfAsync(Guid sessionId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var session = await db.Set<IptvRecordingSession>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == sessionId, TestContext.Current.CancellationToken);
        return session?.Status;
    }

    [Fact]
    public async Task The_account_that_set_the_recording_can_stop_it()
    {
        var (sessionId, owner) = await SeedRecordingAsync();

        var response = await ClientFor(owner).PostAsync($"/api/iptv/dvr/sessions/{sessionId}/stop", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Another_profile_on_the_same_account_cannot_stop_it()
    {
        var (sessionId, owner) = await SeedRecordingAsync();

        var response = await ClientFor(owner, profileId: Guid.NewGuid()).PostAsync($"/api/iptv/dvr/sessions/{sessionId}/stop", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await StatusOfAsync(sessionId)).Should().Be(IptvRecordingSessionStatus.Recording);
    }

    [Fact]
    public async Task Another_profile_on_the_account_cannot_list_its_recordings()
    {
        var account = new Vora.Domain.Entities.Users.User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Family", CanRecordLiveTv = true };
        var parent = new Vora.Domain.Entities.Users.UserProfile { Id = Guid.NewGuid(), Name = "Parent", UserId = account.Id, IsAdmin = true };
        var child = new Vora.Domain.Entities.Users.UserProfile { Id = Guid.NewGuid(), Name = "Child", UserId = account.Id };
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
            db.AddRange(account, parent, child);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var asChild = await ClientFor(account.Id, profileId: child.Id).GetAsync($"/api/iptv/dvr/sessions/{parent.Id}", TestContext.Current.CancellationToken);
        var asParent = await ClientFor(account.Id, profileId: parent.Id).GetAsync($"/api/iptv/dvr/sessions/{parent.Id}", TestContext.Current.CancellationToken);

        asChild.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        asParent.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Another_account_cannot_stop_it()
    {
        var (sessionId, _) = await SeedRecordingAsync();

        var response = await ClientFor(Guid.NewGuid()).PostAsync($"/api/iptv/dvr/sessions/{sessionId}/stop", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await StatusOfAsync(sessionId)).Should().Be(IptvRecordingSessionStatus.Recording);
    }
}
