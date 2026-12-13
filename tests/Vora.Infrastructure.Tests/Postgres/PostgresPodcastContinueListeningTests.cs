using Vora.Domain.Entities.Podcasts;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresPodcastContinueListeningTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Continue_listening_lists_the_profiles_unfinished_episodes_of_shows_it_follows_newest_first()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();

        var account = new User { Email = $"andy-{tag}@example.com", DisplayName = "Andy" };
        var profile = new UserProfile { Name = "Andy", UserId = account.Id };
        var followed = new PodcastShow { FeedUrl = $"https://feeds.example/{tag}/followed", Title = "Hard Fork " + tag };
        var dropped = new PodcastShow { FeedUrl = $"https://feeds.example/{tag}/dropped", Title = "Dropped " + tag };
        PodcastEpisode Episode(PodcastShow show, string title) => new() { PodcastShowId = show.Id, ExternalGuid = title, Title = title, AudioUrl = $"https://cdn.example/{title}.mp3" };
        var recent = Episode(followed, "recent");
        var older = Episode(followed, "older");
        var peeked = Episode(followed, "peeked");
        var finished = Episode(followed, "finished");
        var hidden = Episode(followed, "hidden");
        var unfollowed = Episode(dropped, "unfollowed");
        var now = DateTime.UtcNow;
        PodcastEpisodeProfileState State(PodcastEpisode episode, double position, int minutesAgo, bool played = false, bool hide = false) =>
            new() { ProfileId = profile.Id, PodcastEpisodeId = episode.Id, PositionSeconds = position, IsPlayed = played, HiddenFromContinueListening = hide, LastListenedAt = now.AddMinutes(-minutesAgo) };
        db.AddRange(account, profile, followed, dropped, recent, older, peeked, finished, hidden, unfollowed,
            new PodcastSubscription { ProfileId = profile.Id, PodcastShowId = followed.Id },
            State(recent, 900, 1), State(older, 300, 30), State(peeked, 10, 2), State(finished, 3500, 3, played: true),
            State(hidden, 600, 4, hide: true), State(unfollowed, 600, 5));
        await db.SaveChangesAsync(cancellationToken);

        var repository = new PodcastRepository(db);
        var states = await repository.GetUnfinishedStatesAsync(profile.Id, 30, 10);

        states.Select(s => s.Episode.Title).Should().Equal("recent", "older");
        states[0].Episode.Show.Title.Should().Be("Hard Fork " + tag);
        (await repository.GetUnfinishedStatesAsync(profile.Id, 30, 1)).Select(s => s.Episode.Title).Should().Equal("recent");
    }

    [Fact]
    public async Task A_hidden_episode_comes_back_once_it_is_played_on_but_not_for_a_save_in_the_same_place()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid profileId;
        Guid episodeId;
        await using (var db = database.NewContext())
        {
            var account = new User { Email = $"andy-{tag}@example.com", DisplayName = "Andy" };
            var profile = new UserProfile { Name = "Andy", UserId = account.Id };
            var show = new PodcastShow { FeedUrl = $"https://feeds.example/{tag}", Title = "Hard Fork " + tag };
            var episode = new PodcastEpisode { PodcastShowId = show.Id, ExternalGuid = "1", Title = "Episode 1", AudioUrl = "https://cdn.example/1.mp3" };
            db.AddRange(account, profile, show, episode,
                new PodcastSubscription { ProfileId = profile.Id, PodcastShowId = show.Id },
                new PodcastEpisodeProfileState { ProfileId = profile.Id, PodcastEpisodeId = episode.Id, PositionSeconds = 600 });
            await db.SaveChangesAsync(cancellationToken);
            profileId = profile.Id;
            episodeId = episode.Id;
        }

        async Task<List<string>> ListedAsync()
        {
            await using var db = database.NewContext();
            return (await new PodcastRepository(db).GetUnfinishedStatesAsync(profileId, 30, 10)).Select(s => s.Episode.Title).ToList();
        }

        async Task SaveAsync(double position)
        {
            await using var db = database.NewContext();
            await new PodcastRepository(db).UpsertStateAsync(profileId, episodeId, position, false);
        }

        await using (var db = database.NewContext())
        {
            (await new PodcastRepository(db).HideFromContinueListeningAsync(profileId, episodeId)).Should().BeTrue();
            (await new PodcastRepository(db).HideFromContinueListeningAsync(profileId, Guid.NewGuid())).Should().BeFalse();
        }
        (await ListedAsync()).Should().BeEmpty();

        await SaveAsync(600.4);
        (await ListedAsync()).Should().BeEmpty();

        await SaveAsync(612);
        (await ListedAsync()).Should().Equal("Episode 1");
    }
}
