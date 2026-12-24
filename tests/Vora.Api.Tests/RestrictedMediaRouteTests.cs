using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class RestrictedMediaRouteTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private async Task<(Guid LibraryId, Guid MovieId, Guid SeasonId)> SeedAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var movies = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var shows = new MediaLibrary { Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/tv"] };
        var movie = new Movie { Title = "Hidden film", LibraryId = movies.Id };
        var show = new TvShow { Title = "Hidden show", LibraryId = shows.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        db.AddRange(movies, shows, movie, show, season);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (movies.Id, movie.Id, season.Id);
    }

    private HttpClient Client(bool hasAllLibraryAccess)
    {
        var client = factory.CreateClient();
        var token = JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), hasAllLibraryAccess: hasAllLibraryAccess);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task A_viewer_without_the_library_gets_not_found_from_every_route_about_its_titles()
    {
        var (libraryId, movieId, seasonId) = await SeedAsync();
        var restricted = Client(hasAllLibraryAccess: false);
        var ct = TestContext.Current.CancellationToken;

        foreach (var path in new[]
        {
            $"/api/media/{movieId}",
            $"/api/media/{movieId}/up-next",
            $"/api/media/{movieId}/markers",
            $"/api/media/{movieId}/thumbnails.vtt",
            $"/api/media/{movieId}/artwork",
            $"/api/seasons/{seasonId}",
            $"/api/libraries/{libraryId}",
        })
        {
            (await restricted.GetAsync(path, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);
        }

        (await restricted.PostAsync($"/api/media/{movieId}/played", null, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_viewer_with_every_library_still_reaches_them()
    {
        var (libraryId, movieId, seasonId) = await SeedAsync();
        var everyone = Client(hasAllLibraryAccess: true);
        var ct = TestContext.Current.CancellationToken;

        (await everyone.GetAsync($"/api/media/{movieId}/markers", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await everyone.GetAsync($"/api/media/{movieId}/up-next", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await everyone.GetAsync($"/api/seasons/{seasonId}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await everyone.GetAsync($"/api/libraries/{libraryId}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
