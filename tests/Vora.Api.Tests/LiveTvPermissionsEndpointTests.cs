using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Iptv;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class LiveTvPermissionsEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private async Task<(User Account, UserProfile Main, UserProfile Child)> SeedAsync(bool accountMayRecord, bool childMayRecord)
    {
        var account = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Family", CanRecordLiveTv = accountMayRecord, CanTimeshiftIptv = true };
        var main = new UserProfile { Id = Guid.NewGuid(), Name = "Parent", UserId = account.Id, IsAdmin = true };
        var child = new UserProfile { Id = Guid.NewGuid(), Name = "Child", UserId = account.Id, CanRecordLiveTv = childMayRecord };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.AddRange(account, main, child);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (account, main, child);
    }

    private async Task<LiveTvPermissionsVM?> PermissionsAsync(Guid accountId, Guid profileId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId));
        var response = await client.GetAsync("/api/users/profiles/me/live-tv-permissions", TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<LiveTvPermissionsVM>(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_main_profile_follows_the_account_and_other_profiles_need_their_own_switch_too()
    {
        var (account, main, child) = await SeedAsync(accountMayRecord: true, childMayRecord: false);

        (await PermissionsAsync(account.Id, main.Id))!.CanRecord.Should().BeTrue();
        (await PermissionsAsync(account.Id, child.Id))!.CanRecord.Should().BeFalse();
        (await PermissionsAsync(account.Id, child.Id))!.CanTimeshift.Should().BeTrue();
    }

    [Fact]
    public async Task No_profile_records_when_the_account_may_not()
    {
        var (account, main, child) = await SeedAsync(accountMayRecord: false, childMayRecord: true);

        (await PermissionsAsync(account.Id, main.Id))!.CanRecord.Should().BeFalse();
        (await PermissionsAsync(account.Id, child.Id))!.CanRecord.Should().BeFalse();
    }
}
