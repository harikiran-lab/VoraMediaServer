using Vora.Application.Libraries;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Settings;

public class RatingsKeySavedTests
{
    private readonly ISystemSettingsRepository _repo = Substitute.For<ISystemSettingsRepository>();
    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly IRatingsProvider _imdb = Provider("omdb_imdb", settingsFrom: null);
    private readonly IRatingsProvider _metacritic = Provider("omdb_metacritic", settingsFrom: "omdb_imdb");
    private readonly IRatingsProvider _tmdb = Provider("tmdb_rating", settingsFrom: null);
    private readonly MediaLibrary _usesImdb = new() { Name = "Movies", ThirdPartyRating1ProviderId = "tmdb_rating", ThirdPartyRating2ProviderId = "omdb_imdb" };
    private readonly MediaLibrary _usesMetacritic = new() { Name = "Classics", ThirdPartyRating1ProviderId = "omdb_metacritic" };
    private readonly MediaLibrary _usesTmdbOnly = new() { Name = "Shows", ThirdPartyRating1ProviderId = "tmdb_rating" };
    private readonly SystemSettingsManager _manager;

    public RatingsKeySavedTests()
    {
        _libraries.GetAllLibrariesAsync().Returns([_usesImdb, _usesMetacritic, _usesTmdbOnly]);
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(ILibraryRepository)).Returns(_libraries);
        services.GetService(typeof(ITaskQueueManager)).Returns(_tasks);
        _manager = new SystemSettingsManager(_repo, [_imdb, _metacritic, _tmdb], services);
    }

    private static IRatingsProvider Provider(string id, string? settingsFrom)
    {
        var provider = Substitute.For<IRatingsProvider>();
        provider.Id.Returns(id);
        provider.SettingsFromPluginId.Returns(settingsFrom);
        return provider;
    }

    [Fact]
    public async Task Saving_a_ratings_key_resumes_its_lookups_and_asks_every_library_that_uses_it_again()
    {
        await _manager.UpdatePluginSettingsAsync("omdb_imdb", new Dictionary<string, string> { ["api_key"] = "key" });

        _imdb.Received(1).ResumeLookups();
        _metacritic.Received(1).ResumeLookups();
        _tmdb.DidNotReceive().ResumeLookups();
        _tasks.Received(1).QueueRefreshLibraryRatings(_usesImdb.Id);
        _tasks.Received(1).QueueRefreshLibraryRatings(_usesMetacritic.Id);
        _tasks.DidNotReceive().QueueRefreshLibraryRatings(_usesTmdbOnly.Id, Arg.Any<bool>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task Saving_another_plugins_settings_queues_no_ratings_pass()
    {
        await _manager.UpdatePluginSettingsAsync("opensubtitles", new Dictionary<string, string> { ["api_key"] = "key" });

        _tasks.DidNotReceiveWithAnyArgs().QueueRefreshLibraryRatings(default);
    }
}
