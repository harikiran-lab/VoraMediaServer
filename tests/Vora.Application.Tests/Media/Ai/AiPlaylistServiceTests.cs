using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Ai;
using Vora.Application.Media;
using Vora.Application.Media.Ai;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media.Ai;

// The chat model names and reads; it never picks a song. Songs come from
// FindNearestTracksAsync with the viewer's access, so these pin who is asked,
// with what, and what is never sent.
public class AiPlaylistServiceTests
{
    private readonly IAiPlaylistRepository _repo = Substitute.For<IAiPlaylistRepository>();
    private readonly IMusicRecommendationRepository _recs = Substitute.For<IMusicRecommendationRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IOpenAiClient _openAi = Substitute.For<IOpenAiClient>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();

    private readonly UserProfile _me = new() { Id = Guid.NewGuid(), Name = "Andy", AiMusicPlaylistsEnabled = true };
    private readonly UserProfile _sam = new() { Id = Guid.NewGuid(), Name = "Sam", AiMusicPlaylistsEnabled = true };
    private static readonly MusicAccessFilter CleanOnly = new() { AllowedRatings = new List<string> { "Clean" } };
    private const string EmbeddingModel = "text-embedding-3-small";

    public AiPlaylistServiceTests()
    {
        Server();
        _openAi.IsConfiguredAsync().Returns(true);
        _openAi.GetEmbeddingModelAsync().Returns(EmbeddingModel);
        _users.GetProfileByIdAsync(_me.Id).Returns(_me);
        _users.GetProfileByIdAsync(_sam.Id).Returns(_sam);
        _repo.GetPlayedVectorsAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string>())
            .Returns(Enumerable.Range(0, 6).Select(i => new PlayedVector(new[] { 1f, i }, 3)).ToList());
        _repo.FindNearestTracksAsync(Arg.Any<float[]>(), Arg.Any<MusicAccessFilter>(), Arg.Any<AiTrackFilter>(), Arg.Any<int>())
            .Returns(_ => Enumerable.Range(0, 40).Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 10}", "/art.jpg")).ToList());
        _openAi.EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<IReadOnlyList<string>>().Select(_ => (float[]?)new[] { 0.5f, 0.5f }).ToList());
        _repo.GetTrackArtAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<MusicAccessFilter>()).Returns(new List<AiTrackCandidate>());
    }

    private void Server(bool on = true, bool requests = true, int perDay = 10) =>
        _settings.GetSettingsAsync().Returns(new ServerSetting { EnableAiMusicPlaylists = on, EnableForYou = true, EnableAiPlaylistRequests = requests, AiPlaylistRequestsPerDay = perDay });

    private AiPlaylistService Service() => new(_repo, _recs, _users, _openAi, _settings, new NullTaskProgressReporter(), NullLogger<AiPlaylistService>.Instance);

    private const string RequestJson = """{"title":"Cooking Night","why":"Easy grooves.","search":"warm 90s hip hop","avoid":"sad songs","yearFrom":1990,"yearTo":1999,"songs":20}""";

    // ---------- Requests ----------

    [Fact]
    public async Task A_request_becomes_a_playlist_from_the_library_through_the_viewers_controls()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);

        var result = await Service().CreateFromRequestAsync(_me.Id, "cooking dinner, 90s hip hop, nothing sad", null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Made);
        await _repo.Received().FindNearestTracksAsync(Arg.Any<float[]>(), CleanOnly, Arg.Is<AiTrackFilter>(f => f.YearFrom == 1990 && f.YearTo == 1999), Arg.Any<int>());
        await _repo.Received(1).AddRequestAsync(Arg.Is<GeneratedMix>(m =>
            m.Kind == GeneratedMixKind.Requested && m.Name == "Cooking Night" && m.Prompt == "cooking dinner, 90s hip hop, nothing sad"
            && m.TrackOrder.Count == 20), AiPlaylistService.KeepRequests);
        await _openAi.Received(1).EmbedAsync(Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(l => l.Count == 2 && l[1] == "sad songs"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task No_more_than_two_songs_by_one_artist()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        await Service().CreateFromRequestAsync(_me.Id, "anything", null, CleanOnly, TestContext.Current.CancellationToken);

        saved!.TrackOrder.Should().HaveCount(20);
    }

    [Fact]
    public async Task The_daily_limit_stops_a_request_before_anything_is_sent()
    {
        Server(perDay: 3);
        _repo.CountRequestsSinceAsync(_me.Id, Arg.Any<DateTime>()).Returns(3);

        var result = await Service().CreateFromRequestAsync(_me.Id, "road trip", null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.LimitReached);
        await _openAi.DidNotReceive().CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task Requests_need_the_server_the_request_switch_and_the_profile(bool server, bool requests, bool profile)
    {
        Server(on: server, requests: requests);
        _me.AiMusicPlaylistsEnabled = profile;

        var result = await Service().CreateFromRequestAsync(_me.Id, "road trip", null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Unavailable);
        await _openAi.DidNotReceive().CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task An_empty_request_is_refused()
    {
        (await Service().CreateFromRequestAsync(_me.Id, "   ", null, CleanOnly, TestContext.Current.CancellationToken)).Outcome.Should().Be(AiOutcome.Invalid);
    }

    [Fact]
    public async Task A_chosen_length_is_used_whatever_the_model_says()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        await Service().CreateFromRequestAsync(_me.Id, "road trip", 12, CleanOnly, TestContext.Current.CancellationToken);

        saved!.TrackOrder.Should().HaveCount(12);
        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Is<string>(p => p.Contains("They want 12 songs.")), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task With_no_length_chosen_the_model_picks_one_between_the_limits()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>())
            .Returns("""{"title":"Road Trip","search":"driving rock","songs":400}""");

        await Service().CreateFromRequestAsync(_me.Id, "road trip", null, CleanOnly, TestContext.Current.CancellationToken);

        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Is<string>(p => p.Contains("(10 to 60)")), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
        await _repo.Received().FindNearestTracksAsync(Arg.Any<float[]>(), CleanOnly, Arg.Any<AiTrackFilter>(), AiPlaylistService.MaxRequestSongs * AiPlaylistService.CandidatesPerSong);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(61)]
    public async Task A_length_outside_the_limits_is_refused_before_anything_is_sent(int songs)
    {
        var result = await Service().CreateFromRequestAsync(_me.Id, "road trip", songs, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Invalid);
        await _openAi.DidNotReceive().CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task A_request_is_charged_to_the_profile_that_made_it()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);

        await Service().CreateFromRequestAsync(_me.Id, "road trip", null, CleanOnly, TestContext.Current.CancellationToken);

        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), _me.Id);
    }

    [Fact]
    public async Task Regenerating_rebuilds_the_same_playlist_from_its_words_at_the_new_length()
    {
        var mixId = Guid.NewGuid();
        _repo.GetAiMixAsync(_me.Id, mixId).Returns(new GeneratedMix { Id = mixId, ProfileId = _me.Id, Kind = GeneratedMixKind.Requested, Name = "Cruisin' Vibes", Prompt = "Cruising in the car, upbeat fun music." });
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);

        var result = await Service().RegenerateRequestAsync(_me.Id, mixId, null, 12, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Made);
        result.MixId.Should().Be(mixId);
        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Is<string>(p => p.Contains("Cruising in the car") && p.Contains("They want 12 songs.")), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), _me.Id);
        await _repo.Received(1).RebuildRequestAsync(mixId, Arg.Is<GeneratedMix>(m => m.TrackOrder.Count == 12 && m.Prompt == "Cruising in the car, upbeat fun music."));
        await _repo.DidNotReceive().AddRequestAsync(Arg.Any<GeneratedMix>(), Arg.Any<int>());
    }

    [Fact]
    public async Task Regenerating_uses_new_words_when_given()
    {
        var mixId = Guid.NewGuid();
        _repo.GetAiMixAsync(_me.Id, mixId).Returns(new GeneratedMix { Id = mixId, ProfileId = _me.Id, Kind = GeneratedMixKind.Requested, Name = "Old", Prompt = "old words" });
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);

        await Service().RegenerateRequestAsync(_me.Id, mixId, "rainy sunday", null, CleanOnly, TestContext.Current.CancellationToken);

        await _repo.Received(1).RebuildRequestAsync(mixId, Arg.Is<GeneratedMix>(m => m.Prompt == "rainy sunday"));
    }

    [Fact]
    public async Task Only_a_request_can_be_regenerated()
    {
        var mixId = Guid.NewGuid();
        _repo.GetAiMixAsync(_me.Id, mixId).Returns(new GeneratedMix { Id = mixId, ProfileId = _me.Id, Kind = GeneratedMixKind.Blend, Name = "Andy + Sam" });

        var result = await Service().RegenerateRequestAsync(_me.Id, mixId, null, null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.NothingFound);
        await _openAi.DidNotReceive().CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task Regenerating_counts_against_the_daily_limit()
    {
        var mixId = Guid.NewGuid();
        Server(perDay: 2);
        _repo.CountRequestsSinceAsync(_me.Id, Arg.Any<DateTime>()).Returns(2);
        _repo.GetAiMixAsync(_me.Id, mixId).Returns(new GeneratedMix { Id = mixId, ProfileId = _me.Id, Kind = GeneratedMixKind.Requested, Name = "x", Prompt = "x" });

        var result = await Service().RegenerateRequestAsync(_me.Id, mixId, null, 30, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.LimitReached);
    }

    [Fact]
    public async Task Only_requests_and_blends_can_be_deleted()
    {
        var mixId = Guid.NewGuid();
        _repo.DeleteAiMixAsync(_me.Id, mixId, Arg.Any<IReadOnlyCollection<GeneratedMixKind>>()).Returns(true);

        (await Service().DeleteAsync(_me.Id, mixId)).Should().BeTrue();

        await _repo.Received(1).DeleteAiMixAsync(_me.Id, mixId, Arg.Is<IReadOnlyCollection<GeneratedMixKind>>(k =>
            k.Count == 2 && k.Contains(GeneratedMixKind.Requested) && k.Contains(GeneratedMixKind.Blend)));
    }

    // ---------- Weekly ----------

    private const string WeeklyJson = """
    {"playlists":[
      {"title":"Late Night Drive","why":"Moodier stuff.","search":"moody night driving rock"},
      {"title":"Pop Punk Summer","why":"Loud and fast.","search":"upbeat pop punk"},
      {"title":"Acoustic Hours","why":"Unplugged.","search":"acoustic singer songwriter"},
      {"title":"Throwbacks","why":"2000s.","search":"2000s radio rock"}],
     "bridge":{"title":"Punk to Country","why":"From one favourite to another.","from":"fast punk rock","to":"modern country"}}
    """;

    [Fact]
    public async Task A_due_profile_gets_four_themes_and_a_bridge_with_one_chat_and_one_embedding_call()
    {
        _repo.GetProfilesDueForWeeklyAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>()).Returns(new List<Guid> { _me.Id });
        _recs.GetTopArtistsForProfileAsync(_me.Id, Arg.Any<MusicAccessFilter>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(new List<ArtistPlayScore> { new() { ArtistId = Guid.NewGuid(), ArtistName = "blink-182", Score = 10 } });
        _recs.GetGenresForArtistsAsync(Arg.Any<IEnumerable<Guid>>()).Returns(new Dictionary<Guid, List<string>>());
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(WeeklyJson);
        IReadOnlyList<GeneratedMix>? saved = null;
        await _repo.ReplaceWeeklyAsync(_me.Id, Arg.Do<IReadOnlyList<GeneratedMix>>(m => saved = m));

        (await Service().GenerateWeeklyForDueProfilesAsync(false, TestContext.Current.CancellationToken)).Should().Be(1);

        saved!.Count(m => m.Kind == GeneratedMixKind.AiPlaylist).Should().Be(4);
        saved!.Should().ContainSingle(m => m.Kind == GeneratedMixKind.Bridge && m.Name == "Punk to Country");
        saved!.First().Description.Should().Be("Moodier stuff.");
        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
        await _openAi.Received(1).EmbedAsync(Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(l => l.Count == 6), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Weekly_playlists_follow_the_profiles_own_parental_controls()
    {
        _me.AllowedMusicRatings = new List<string> { "Clean" };
        _me.BlockUnratedContent = true;
        _repo.GetProfilesDueForWeeklyAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>()).Returns(new List<Guid> { _me.Id });
        _recs.GetTopArtistsForProfileAsync(_me.Id, Arg.Any<MusicAccessFilter>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(new List<ArtistPlayScore> { new() { ArtistId = Guid.NewGuid(), ArtistName = "blink-182", Score = 10 } });
        _recs.GetGenresForArtistsAsync(Arg.Any<IEnumerable<Guid>>()).Returns(new Dictionary<Guid, List<string>>());
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(WeeklyJson);

        await Service().GenerateWeeklyForDueProfilesAsync(false, TestContext.Current.CancellationToken);

        await _repo.Received().FindNearestTracksAsync(Arg.Any<float[]>(),
            Arg.Is<MusicAccessFilter>(a => a.AllowedRatings.SequenceEqual(new[] { "Clean" }) && a.BlockUnratedContent),
            Arg.Any<AiTrackFilter>(), Arg.Any<int>());
        await _repo.DidNotReceive().FindNearestTracksAsync(Arg.Any<float[]>(),
            Arg.Is<MusicAccessFilter>(a => a.AllowedRatings.Count == 0), Arg.Any<AiTrackFilter>(), Arg.Any<int>());
    }

    [Fact]
    public async Task Nothing_is_sent_while_the_server_has_AI_playlists_off()
    {
        Server(on: false);

        (await Service().GenerateWeeklyForDueProfilesAsync(true, TestContext.Current.CancellationToken)).Should().Be(0);

        await _repo.DidNotReceive().GetProfilesDueForWeeklyAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>());
    }

    // ---------- Blends ----------

    [Fact]
    public async Task A_blend_needs_no_chat_call_and_uses_the_viewers_controls()
    {
        _repo.GetBlendPartnersAsync(_me.Id).Returns(new List<BlendPartner> { new(_sam.Id, "Sam", null) });

        var result = await Service().CreateBlendAsync(_me.Id, _sam.Id, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Made);
        await _repo.Received(1).ReplaceBlendAsync(Arg.Is<GeneratedMix>(m => m.Kind == GeneratedMixKind.Blend && m.Name == "Andy + Sam" && m.PartnerProfileId == _sam.Id));
        await _repo.Received().FindNearestTracksAsync(Arg.Any<float[]>(), CleanOnly, Arg.Any<AiTrackFilter>(), Arg.Any<int>());
        await _openAi.DidNotReceive().CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
    }

    // Someone who switched AI playlists off can't be blended with.
    [Fact]
    public async Task A_profile_that_is_not_a_partner_cannot_be_blended_with()
    {
        _repo.GetBlendPartnersAsync(_me.Id).Returns(new List<BlendPartner>());

        (await Service().CreateBlendAsync(_me.Id, _sam.Id, CleanOnly, TestContext.Current.CancellationToken)).Outcome.Should().Be(AiOutcome.PartnerUnavailable);
    }

    // ---------- Reading ----------

    [Fact]
    public async Task An_opted_out_profile_sees_nothing()
    {
        _me.AiMusicPlaylistsEnabled = false;

        var vm = await Service().GetForProfileAsync(_me.Id, MusicAccessFilter.Unrestricted);

        vm.Enabled.Should().BeFalse();
        await _repo.DidNotReceive().GetAiMixesAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_blend_with_someone_who_has_since_opted_out_is_hidden()
    {
        var stillIn = new GeneratedMix { Name = "Andy + Sam", Kind = GeneratedMixKind.Blend, PartnerProfileId = _sam.Id };
        var optedOut = new GeneratedMix { Name = "Andy + Kid", Kind = GeneratedMixKind.Blend, PartnerProfileId = Guid.NewGuid() };
        _repo.GetAiMixesAsync(_me.Id).Returns(new List<GeneratedMix> { stillIn, optedOut });
        _repo.GetBlendPartnersAsync(_me.Id).Returns(new List<BlendPartner> { new(_sam.Id, "Sam", null) });

        var vm = await Service().GetForProfileAsync(_me.Id, MusicAccessFilter.Unrestricted);

        vm.Blends.Select(b => b.Name).Should().Equal("Andy + Sam");
        vm.Blends.Single().PartnerName.Should().Be("Sam");
    }

    // ---------- Parsing what the AI sends back ----------

    [Fact]
    public void A_malformed_reply_is_no_plan_rather_than_an_error()
    {
        AiPlaylistService.ParseWeekly("not json").Should().BeNull();
        AiPlaylistService.ParseRequest("{\"title\":\"x\"}").Should().BeNull();
    }

    [Fact]
    public void Null_numbers_in_a_reply_are_treated_as_not_given()
    {
        var plan = AiPlaylistService.ParseRequest("""{"title":"90s Rock","search":"90s rock and punk","yearFrom":null,"yearTo":"1999","songs":null}""");

        plan.Should().NotBeNull();
        plan!.YearFrom.Should().BeNull();
        plan.YearTo.Should().BeNull();
        plan.Songs.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_reply_that_is_not_an_object_is_no_plan()
    {
        AiPlaylistService.ParseRequest("[1,2]").Should().BeNull();
        AiPlaylistService.ParseWeekly("\"x\"").Should().BeNull();
        AiPlaylistService.ParseWeekly("""{"playlists":[null,"x"]}""")!.Playlists.Should().BeEmpty();
    }

    [Fact]
    public void Titles_are_trimmed_to_size_and_impossible_years_are_ignored()
    {
        var plan = AiPlaylistService.ParseRequest("""{"title":"An extremely long playlist title that goes on and on","search":"x","yearFrom":42,"yearTo":2001}""");

        plan!.Title.Length.Should().BeLessThanOrEqualTo(40);
        plan.YearFrom.Should().BeNull();
        plan.YearTo.Should().Be(2001);
    }

    [Fact]
    public void Vectors_are_blended_and_normalised()
    {
        var v = AiPlaylistService.Blend(new[] { 1f, 0f }, 1f, new[] { 0f, 1f }, 1f);

        v[0].Should().BeApproximately(0.7071f, 0.001f);
        v[1].Should().BeApproximately(0.7071f, 0.001f);
    }
    [Fact]
    public void When_two_per_artist_cannot_fill_the_list_each_artist_is_let_in_again()
    {
        var candidates = Enumerable.Range(0, 40)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 5}", null))
            .ToList();

        var pick = AiPlaylistService.PickVaried(candidates, 18, new HashSet<Guid>());

        pick.Tracks.Should().HaveCount(18);
        pick.PerArtist.Should().Be(4);
        pick.Tracks.GroupBy(c => c.ArtistKey).Select(g => g.Count()).Should().OnlyContain(n => n >= 3);
    }

    [Fact]
    public void The_per_artist_cap_keeps_rising_until_the_list_is_full()
    {
        var candidates = Enumerable.Range(0, 12)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 2}", null))
            .ToList();

        var pick = AiPlaylistService.PickVaried(candidates, 10, new HashSet<Guid>());

        pick.Tracks.Should().HaveCount(10);
        pick.PerArtist.Should().Be(5);
    }

    [Fact]
    public void Two_per_artist_still_holds_when_the_pool_is_varied_enough()
    {
        var candidates = Enumerable.Range(0, 100)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 30}", null))
            .ToList();

        var pick = AiPlaylistService.PickVaried(candidates, 60, new HashSet<Guid>());

        pick.Tracks.Should().HaveCount(60);
        pick.PerArtist.Should().Be(AiPlaylistService.MaxPerArtist);
    }

    [Fact]
    public void Running_out_of_matches_ends_the_list_short()
    {
        var candidates = Enumerable.Range(0, 7)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 3}", null))
            .ToList();

        var pick = AiPlaylistService.PickVaried(candidates, 25, new HashSet<Guid>());

        pick.Tracks.Should().HaveCount(7);
    }

    [Fact]
    public void Picks_keep_the_nearest_first_order()
    {
        var candidates = Enumerable.Range(0, 12)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 2}", null))
            .ToList();

        var pick = AiPlaylistService.PickVaried(candidates, 6, new HashSet<Guid>());

        pick.Tracks.Select(c => candidates.IndexOf(c)).Should().BeInAscendingOrder();
    }

    [Fact]
    public void Songs_already_used_by_another_playlist_are_skipped()
    {
        var candidates = Enumerable.Range(0, 10)
            .Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i}", null))
            .ToList();
        var used = new HashSet<Guid> { candidates[0].TrackId, candidates[1].TrackId };

        var pick = AiPlaylistService.PickVaried(candidates, 5, used);

        pick.Tracks.Should().NotContain(c => c.TrackId == candidates[0].TrackId || c.TrackId == candidates[1].TrackId);
        used.Should().HaveCount(7);
    }

    [Fact]
    public void A_song_the_library_has_twice_is_picked_once_as_its_better_copy()
    {
        var mp3 = new AiTrackCandidate(Guid.NewGuid(), "The Chainsmokers", null, 0.40, "High", 175, "mp3", 44100, 320);
        var other = new AiTrackCandidate(Guid.NewGuid(), "Daft Punk", null, 0.41, "High Fidelity", 330, "mp3", 44100, 320);
        var flac = new AiTrackCandidate(Guid.NewGuid(), "The Chainsmokers", null, 0.42, "High", 175, "flac", 44100, 959);
        var used = new HashSet<Guid>();

        var pick = AiPlaylistService.PickVaried(new[] { mp3, other, flac }, 10, used);

        pick.Tracks.Select(t => t.TrackId).Should().Equal(flac.TrackId, other.TrackId);
        pick.Copies.Should().Be(1);
        used.Should().Contain(new[] { mp3.TrackId, flac.TrackId });
    }

    [Fact]
    public void A_song_another_playlist_used_is_skipped_whichever_copy_it_used()
    {
        var mp3 = new AiTrackCandidate(Guid.NewGuid(), "The Chainsmokers", null, 0.40, "High", 175, "mp3", 44100, 320);
        var flac = new AiTrackCandidate(Guid.NewGuid(), "The Chainsmokers", null, 0.42, "High", 175, "flac", 44100, 959);
        var other = new AiTrackCandidate(Guid.NewGuid(), "Daft Punk", null, 0.43, "Musique", 270, "mp3", 44100, 320);

        var pick = AiPlaylistService.PickVaried(new[] { mp3, flac, other }, 10, new HashSet<Guid> { mp3.TrackId });

        pick.Tracks.Select(t => t.TrackId).Should().Equal(other.TrackId);
    }

    private static List<AiTrackCandidate> At(params double[] distances) =>
        distances.Select((d, i) => new AiTrackCandidate(Guid.NewGuid(), $"artist{i % 10}", null, d)).ToList();

    private void Candidates(List<AiTrackCandidate> nearestFirst) =>
        _repo.FindNearestTracksAsync(Arg.Any<float[]>(), Arg.Any<MusicAccessFilter>(), Arg.Any<AiTrackFilter>(), Arg.Any<int>()).Returns(_ => nearestFirst);

    [Fact]
    public void The_limit_is_measured_from_the_tenth_nearest_song()
    {
        var nearestFirst = At(0.53, 0.56, 0.56, 0.57, 0.57, 0.57, 0.58, 0.58, 0.58, 0.58, 0.60, 0.62, 0.63);

        AiPlaylistService.MatchLimit(nearestFirst, 0.04).Should().BeApproximately(0.62, 1e-9);
    }

    [Fact]
    public void A_song_whose_title_repeats_the_request_does_not_shrink_the_limit()
    {
        var withOutlier = At(0.45, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58);
        var without = At(0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58, 0.58);

        AiPlaylistService.MatchLimit(withOutlier, 0.04).Should().Be(AiPlaylistService.MatchLimit(without, 0.04));
    }

    [Fact]
    public void The_limit_never_passes_the_ceiling()
    {
        AiPlaylistService.MatchLimit(At(0.69, 0.69, 0.69), 0.10).Should().Be(AiPlaylistService.MaxMatchDistance);
        AiPlaylistService.MatchLimit(At(), 0.04).Should().Be(0);
    }

    [Fact]
    public async Task A_request_the_library_cannot_fill_comes_back_short_not_padded()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        Candidates(At(Enumerable.Range(0, 40).Select(i => i < 12 ? 0.58 : 0.66).ToArray()));
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        var result = await Service().CreateFromRequestAsync(_me.Id, "anything", null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.Made);
        saved!.TrackOrder.Should().HaveCount(12);
    }

    [Fact]
    public async Task Close_matches_spread_out_gradually_fill_the_list()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        Candidates(At(Enumerable.Range(0, 200).Select(i => 0.55 + i * 0.0004).ToArray()));
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        await Service().CreateFromRequestAsync(_me.Id, "house party music", null, CleanOnly, TestContext.Current.CancellationToken);

        saved!.TrackOrder.Should().HaveCount(20);
    }

    [Fact]
    public async Task A_request_with_almost_nothing_close_enough_is_nothing_found()
    {
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        Candidates(At(Enumerable.Range(0, 40).Select(i => i < 3 ? 0.60 : 0.78).ToArray()));

        var result = await Service().CreateFromRequestAsync(_me.Id, "jazz for dinner", null, CleanOnly, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AiOutcome.NothingFound);
        await _repo.DidNotReceive().AddRequestAsync(Arg.Any<GeneratedMix>(), Arg.Any<int>());
    }

    [Fact]
    public async Task The_window_comes_from_the_server_setting()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { EnableAiMusicPlaylists = true, EnableForYou = true, EnableAiPlaylistRequests = true, AiPlaylistRequestsPerDay = 10, AiPlaylistMatchWindow = 0.10 });
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>()).Returns(RequestJson);
        Candidates(At(Enumerable.Range(0, 40).Select(i => i < 12 ? 0.58 : 0.66).ToArray()));
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        await Service().CreateFromRequestAsync(_me.Id, "anything", null, CleanOnly, TestContext.Current.CancellationToken);

        saved!.TrackOrder.Should().HaveCount(20);
    }

    [Fact]
    public async Task An_ai_playlist_cover_is_a_mosaic_of_different_artists_covers()
    {
        var tracks = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();
        var mix = new GeneratedMix { Name = "Cooking Night", Kind = GeneratedMixKind.Requested, ArtworkUrl = "/a.jpg", TrackOrder = tracks };
        _repo.GetAiMixesAsync(_me.Id).Returns(new List<GeneratedMix> { mix });
        _repo.GetBlendPartnersAsync(_me.Id).Returns(new List<BlendPartner>());
        _repo.GetTrackArtAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<MusicAccessFilter>()).Returns(new List<AiTrackCandidate>
        {
            new(tracks[0], "A", "/a.jpg"),
            new(tracks[1], "A", "/a2.jpg"),
            new(tracks[2], "B", "/b.jpg"),
            new(tracks[3], "C", "/c.jpg"),
            new(tracks[4], "D", "/d.jpg"),
            new(tracks[5], "E", "/e.jpg"),
        });

        var vm = await Service().GetForProfileAsync(_me.Id, MusicAccessFilter.Unrestricted);

        vm.Requests.Single().ArtworkUrls.Should().Equal("/a.jpg", "/b.jpg", "/c.jpg", "/d.jpg");
    }

    [Fact]
    public void A_mosaic_fills_from_the_same_artist_when_there_are_too_few_artists()
    {
        var urls = MixCoverArt.Pick(new[]
        {
            new AiTrackCandidate(Guid.NewGuid(), "A", "/a1.jpg"),
            new AiTrackCandidate(Guid.NewGuid(), "A", "/a2.jpg"),
            new AiTrackCandidate(Guid.NewGuid(), "B", "/b1.jpg"),
            new AiTrackCandidate(Guid.NewGuid(), "B", "/b1.jpg"),
            new AiTrackCandidate(Guid.NewGuid(), "C", null),
        });

        urls.Should().Equal("/a1.jpg", "/b1.jpg", "/a2.jpg");
    }

    [Fact]
    public void Only_ai_mixes_use_a_mosaic()
    {
        MixCoverArt.UsesMosaic(GeneratedMixKind.Requested).Should().BeTrue();
        MixCoverArt.UsesMosaic(GeneratedMixKind.AiPlaylist).Should().BeTrue();
        MixCoverArt.UsesMosaic(GeneratedMixKind.DailyMix).Should().BeFalse();
    }

    private void Answers(params string[] replies) =>
        _openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>())
            .Returns(replies[0], replies.Skip(1).ToArray());

    private const string ProfileRequestJson = """
    {"title":"House Party","why":"Keeps the room moving.","genres":["house","dance"],"moods":["Euphoric","upbeat"],"energy":"high",
     "themes":["partying"],"goodFor":["party","dancing"],"instrumental":false,"avoid":"slow ballads","yearFrom":1990,"yearTo":null,"songs":20,"ordered":false}
    """;

    [Theory]
    [InlineData("90's rock and punk rock", true)]
    [InlineData("songs from the 1980s", true)]
    [InlineData("hits from 2004", true)]
    [InlineData("nineties grunge", true)]
    [InlineData("recent indie", true)]
    [InlineData("House party music", false)]
    [InlineData("Upbeat road trip", false)]
    [InlineData("new wave for a rainy day", false)]
    public void An_era_counts_only_when_the_request_names_one(string request, bool named)
    {
        AiPlaylistService.NamesAnEra(request).Should().Be(named);
    }

    [Fact]
    public async Task Years_the_request_never_mentioned_are_not_applied()
    {
        Answers(ProfileRequestJson);

        await Service().CreateFromRequestAsync(_me.Id, "House party music", null, CleanOnly, TestContext.Current.CancellationToken);

        await _repo.Received().FindNearestTracksAsync(Arg.Any<float[]>(), CleanOnly, Arg.Is<AiTrackFilter>(f => f.YearFrom == null && f.YearTo == null), Arg.Any<int>());
    }

    [Fact]
    public async Task A_request_is_searched_by_its_profile()
    {
        Answers(ProfileRequestJson);

        await Service().CreateFromRequestAsync(_me.Id, "House party music", null, CleanOnly, TestContext.Current.CancellationToken);

        await _openAi.Received(1).EmbedAsync(Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(l =>
            l[0] == "Genre: house, dance. Mood: euphoric, upbeat. Energy: high. Themes: partying. Good for: party, dancing" && l[1] == "slow ballads"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_request_whose_order_does_not_matter_makes_one_call()
    {
        Answers(ProfileRequestJson);

        await Service().CreateFromRequestAsync(_me.Id, "House party music", null, CleanOnly, TestContext.Current.CancellationToken);

        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>());
        await _repo.DidNotReceive().GetTracksForOrderingAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_request_that_builds_is_put_in_order_by_a_second_call()
    {
        var candidates = Enumerable.Range(0, 40).Select(i => new AiTrackCandidate(Guid.NewGuid(), $"artist{i}", null, 0.5)).ToList();
        _repo.FindNearestTracksAsync(Arg.Any<float[]>(), Arg.Any<MusicAccessFilter>(), Arg.Any<AiTrackFilter>(), Arg.Any<int>()).Returns(candidates);
        _repo.GetTracksForOrderingAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(ci => ci.Arg<IReadOnlyCollection<Guid>>().Select(id => new TrackForOrdering(id, "Song", "Artist", Vora.Domain.Enums.TrackEnergy.Low, new List<string> { "calm" })).ToList());
        var ordered = ProfileRequestJson.Replace("\"songs\":20,\"ordered\":false", "\"songs\":3,\"ordered\":true");
        Answers(ordered, """{"order":[2,0,1]}""");
        GeneratedMix? saved = null;
        await _repo.AddRequestAsync(Arg.Do<GeneratedMix>(m => saved = m), Arg.Any<int>());

        await Service().CreateFromRequestAsync(_me.Id, "A road trip that builds from calm to loud", null, CleanOnly, TestContext.Current.CancellationToken);

        saved!.TrackOrder.Should().Equal(new[] { candidates[2], candidates[0], candidates[1] }
            .Concat(candidates.Skip(3).Take(AiPlaylistService.MinRequestSongs - 3))
            .Select(c => c.TrackId));
        await _openAi.Received(1).CompleteJsonAsync(Arg.Any<string>(), Arg.Is<string>(p => p.Contains("Put these songs in the order")), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), _me.Id);
    }

    [Fact]
    public void An_order_answer_that_skips_or_repeats_songs_still_keeps_every_song_once()
    {
        var tracks = Enumerable.Range(0, 4).Select(i => new AiTrackCandidate(Guid.NewGuid(), $"a{i}", null, 0.5)).ToList();

        AiPlaylistService.ApplyOrder(tracks, """{"order":[3,3,9,1]}""").Should().Equal(tracks[3], tracks[1], tracks[0], tracks[2]);
        AiPlaylistService.ApplyOrder(tracks, "not json").Should().Equal(tracks);
        AiPlaylistService.ApplyOrder(tracks, null).Should().Equal(tracks);
    }

    [Fact]
    public void A_weekly_answer_in_profile_shape_is_read_for_themes_and_both_ends_of_the_bridge()
    {
        var plan = AiPlaylistService.ParseWeekly("""
        {"playlists":[{"title":"Late Night Drive","why":"For after dark.","genres":["synthwave"],"moods":["brooding","mysterious"],"energy":"medium","goodFor":["night drive"]}],
         "bridge":{"title":"Punk to Pop","why":"From loud to bright.","from":{"genres":["punk"],"energy":"high"},"to":{"genres":["pop"],"moods":["bright","happy"]}}}
        """);

        plan!.Playlists.Single().Search.Should().Be("Genre: synthwave. Mood: dark, mysterious. Energy: medium. Good for: night drive");
        plan.Bridge!.From.Should().Be("Genre: punk. Energy: high");
        plan.Bridge.To.Should().Be("Genre: pop. Mood: happy");
    }

    [Fact]
    public void A_request_for_no_lyrics_is_searched_as_instrumental()
    {
        var plan = AiPlaylistService.ParseRequest("""{"title":"Focus","genres":["ambient"],"moods":["calm"],"energy":"low","instrumental":true}""");

        plan!.Search.Should().Be("Genre: ambient. Mood: calm. Energy: low. Instrumental");
    }

    [Fact]
    public void Requests_and_weekly_themes_pick_moods_from_the_same_list_as_songs()
    {
        var moods = "2 to 4 of: " + string.Join(", ", SongMoods.All);

        AiPlaylistService.RequestPrompt("rainy sunday").Should().Contain(moods);
        AiPlaylistService.WeeklyPrompt(new[] { "Portishead" }, new[] { "trip hop" }).Should().Contain(moods);
    }

    [Fact]
    public void Left_to_the_ai_the_length_follows_what_the_playlist_is_for_with_no_single_default()
    {
        var prompt = AiPlaylistService.RequestPrompt("upbeat road trip");

        prompt.Should().Contain("a party, road trip, workout or long drive wants 45 to 60");
        prompt.Should().Contain("a short moment such as a coffee, a shower or winding down, 12 to 20");
        prompt.Should().NotContain($"Use {AiPlaylistService.PlaylistLength}");
        AiPlaylistService.RequestPrompt("upbeat road trip", 40).Should().Contain("They want 40 songs.").And.NotContain("45 to 60");
    }

    [Theory]
    [InlineData("45", 45)]
    [InlineData("\"45\"", 45)]
    [InlineData("45.0", 45)]
    [InlineData("\"lots\"", AiPlaylistService.PlaylistLength)]
    public void The_chosen_length_is_read_whether_it_comes_back_as_a_number_or_text(string value, int songs)
    {
        var plan = AiPlaylistService.ParseRequest($$"""{"title":"Road Trip","genres":["rock"],"moods":["upbeat"],"songs":{{value}}}""");

        plan.Should().NotBeNull();
        plan?.Songs.Should().Be(songs);
    }
}
