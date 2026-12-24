using Microsoft.EntityFrameworkCore;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Media.ViewModels;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresEpisodeRangeListTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed class GreenAcres
    {
        private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

        public Guid AccountId { get; } = Guid.NewGuid();
        public Guid ProfileId { get; } = Guid.NewGuid();
        public Season Season { get; private set; } = new() { Title = "Season 3", SeasonNumber = 3 };
        public Episode Before { get; private set; } = new() { Title = "Lisa's Mudder Comes for a Visit", EpisodeNumber = 31 };
        public Episode Double { get; private set; } = new() { Title = "Abner Come Home / Pigs Is Pigs", EpisodeNumber = 32, EndEpisodeNumber = 33 };
        public Episode After { get; private set; } = new() { Title = "The Ugly Duckling", EpisodeNumber = 34 };

        public async Task SeedAsync(VoraDbContext db)
        {
            var library = new MediaLibrary { Name = "Shows " + _tag, Type = LibraryType.TvShow, FolderPaths = new List<string> { "/tv/" + _tag } };
            var show = new TvShow { Title = "Green Acres " + _tag, LibraryId = library.Id };
            Season.TvShowId = show.Id;
            Season.LibraryId = library.Id;
            foreach (var episode in new[] { Before, Double, After })
            {
                episode.SeasonId = Season.Id;
                episode.LibraryId = library.Id;
            }
            var part = new MediaPart { FilePath = $"/tv/{_tag}/Green Acres - S03E32-E33.mkv", MediaItemId = Double.Id, Duration = TimeSpan.FromMinutes(51) };
            var account = new User { Id = AccountId, Email = $"{_tag}@example.com", DisplayName = "Viewer " + _tag };
            var profile = new UserProfile { Id = ProfileId, Name = "Viewer", UserId = account.Id };
            var device = new ClientDevice { DeviceId = "web-" + _tag, ClientName = "Vora Web", DeviceName = "Web Browser" };
            db.AddRange(library, show, Season, Before, Double, After, part, account, profile, device);
            db.Add(new MediaItemAnalysis { MediaItemId = Double.Id, Duration = TimeSpan.FromMinutes(51) });
            db.UserMediaStates.AddRange(
                new UserMediaState { ProfileId = ProfileId, MediaItemId = Before.Id, IsPlayed = true, LastPlayedAt = DateTime.UtcNow.AddMinutes(-90) },
                new UserMediaState { ProfileId = ProfileId, MediaItemId = Double.Id, ResumePositionSeconds = 1500, LastPlayedAt = DateTime.UtcNow.AddMinutes(-30) });
            var started = DateTime.UtcNow.AddMinutes(-55);
            db.StreamSessions.Add(new StreamSession
            {
                MediaItemId = Double.Id,
                MediaPartId = part.Id,
                UserId = account.Id,
                UserProfileId = ProfileId,
                ClientDeviceId = device.Id,
                Strategy = "DirectPlay",
                VideoStrategy = "DirectPlay",
                AudioStrategy = "DirectPlay",
                SubtitleStrategy = "None",
                StartedAt = started,
                LastPingAt = started.AddMinutes(25),
                EndedAt = started.AddMinutes(25),
                CurrentPosition = 1500,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
    }

    private async Task<(GreenAcres Show, VoraDbContext Db)> SeedAsync()
    {
        var show = new GreenAcres();
        var db = database.NewContext();
        await show.SeedAsync(db);
        return (show, db);
    }

    [Fact]
    public async Task A_continue_watching_tile_for_a_two_episode_file_carries_both_numbers()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (show, db) = await SeedAsync();
        await using var _ = db;

        var tile = (await new UserMediaStateRepository(db).GetContinueWatchingAsync(show.ProfileId, MediaAccessFilter.Everything, 15)).Should().ContainSingle().Subject;

        tile.Id.Should().Be(show.Double.Id);
        tile.EpisodeNumber.Should().Be(32);
        tile.EndEpisodeNumber.Should().Be(33);
    }

    [Fact]
    public async Task Up_next_names_the_range_and_moves_on_past_its_last_episode()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (show, db) = await SeedAsync();
        await using var _ = db;
        var upNext = new UserMediaStateRepository(db);

        var fromTheSeason = await upNext.GetUpNextAsync(show.Season.Id, null, null, show.ProfileId, MediaAccessFilter.Everything);
        var fromTheDouble = await upNext.GetUpNextAsync(show.Double.Id, null, null, show.ProfileId, MediaAccessFilter.Everything);
        var fromBefore = await upNext.GetUpNextAsync(show.Before.Id, null, null, show.ProfileId, MediaAccessFilter.Everything);

        var seasonPick = fromTheSeason.NextItem.Should().BeOfType<UpNextItemVM>().Subject;
        seasonPick.Id.Should().Be(show.Double.Id);
        seasonPick.EndEpisodeNumber.Should().Be(33);
        var afterTheDouble = fromTheDouble.NextItem.Should().BeOfType<UpNextItemVM>().Subject;
        afterTheDouble.Id.Should().Be(show.After.Id);
        afterTheDouble.EndEpisodeNumber.Should().BeNull();
        var afterBefore = fromBefore.NextItem.Should().BeOfType<UpNextItemVM>().Subject;
        afterBefore.Id.Should().Be(show.Double.Id);
        afterBefore.EndEpisodeNumber.Should().Be(33);
    }

    [Fact]
    public async Task Watch_history_names_the_range()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (show, db) = await SeedAsync();
        await using var _ = db;

        var admin = await new StreamRepository(db).GetGroupedHistoryAsync(
            new StreamHistoryQuery(1, 25, string.Empty, show.ProfileId, TimeZoneInfo.Utc, [], []));
        var profile = await new UserRepository(db).GetUserPlayHistoryAsync(show.AccountId, show.ProfileId, 1, 25, string.Empty, string.Empty);

        var adminRow = admin.Data.Should().ContainSingle().Subject;
        adminRow.EpisodeNumber.Should().Be(32);
        adminRow.EndEpisodeNumber.Should().Be(33);
        var profileRow = profile.Data.Should().ContainSingle().Subject;
        profileRow.EpisodeNumber.Should().Be(32);
        profileRow.EndEpisodeNumber.Should().Be(33);
    }

    [Fact]
    public async Task A_library_tile_carries_the_range_and_a_single_episode_none()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (show, db) = await SeedAsync();
        await using var _ = db;

        var tiles = await db.MediaItems.AsNoTracking()
            .Where(m => m.Id == show.Double.Id || m.Id == show.After.Id)
            .Select(LibraryItemVM.ProjectionFor(show.ProfileId, db.UserMediaStates, db.UserMediaRatings))
            .ToListAsync(TestContext.Current.CancellationToken);

        tiles.Single(t => t.Id == show.Double.Id).EndEpisodeNumber.Should().Be(33);
        tiles.Single(t => t.Id == show.After.Id).EndEpisodeNumber.Should().BeNull();
    }
}
