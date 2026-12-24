using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Media;

public class TrackLyricsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-lyrics-" + Guid.NewGuid().ToString("N"));
    private readonly IMusicRepository _repository = Substitute.For<IMusicRepository>();
    private readonly ILyricsProvider _lrclib = Substitute.For<ILyricsProvider>();
    private readonly List<string> _artistsAsked = [];
    private readonly Guid _trackId = Guid.NewGuid();
    private readonly Guid _albumId = Guid.NewGuid();

    public TrackLyricsTests()
    {
        Directory.CreateDirectory(_root);
        _lrclib.ProviderName.Returns("LRClib");
        _lrclib.GetLyricsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _artistsAsked.Add((string)call[0]);
                return (string)call[0] == "Bessie Smith"
                    ? new LyricsResult { PlainLyrics = "Gee, but it's hard to love someone", ProviderName = "LRClib" }
                    : null;
            });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private LyricsManager Manager() =>
        new(_repository, new LocalLyricsReader(NullLogger<LocalLyricsReader>.Instance), [_lrclib], NullLogger<LyricsManager>.Instance);

    private void Track(string? trackArtist, string albumArtist, bool isCompilation, string? filePath = null)
    {
        var artist = new Artist { Id = Guid.NewGuid(), Name = albumArtist };
        var album = new Album { Id = _albumId, Title = "Jazz Age Recordings 1911-1925", Artist = artist, ArtistId = artist.Id, IsCompilation = isCompilation };
        var track = new Track { Id = _trackId, Title = "Downhearted Blues", Artist = trackArtist, AlbumId = _albumId, DurationSeconds = 205 };
        _repository.GetTrackByIdAsync(_trackId, Arg.Any<MusicAccessFilter>()).Returns(track);
        _repository.GetAlbumByIdAsync(_albumId, Arg.Any<MusicAccessFilter>()).Returns(album);
        _repository.GetTrackFilePathAsync(_trackId, Arg.Any<MusicAccessFilter>()).Returns(filePath);
    }

    private Task<LyricsResult?> Lyrics() => Manager().GetTrackLyricsAsync(_trackId, MusicAccessFilter.Unrestricted, CancellationToken.None);

    private string Wav(string fileName, string? embeddedLyrics = null)
    {
        var full = Path.Combine(_root, fileName);
        const int dataBytes = 64;
        using (var stream = new FileStream(full, FileMode.Create))
        using (var w = new BinaryWriter(stream))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray()); w.Write("fmt "u8.ToArray());
            w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(44100); w.Write(44100 * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataBytes); w.Write(new byte[dataBytes]);
        }
        if (embeddedLyrics != null)
        {
            using var tagFile = TagLib.File.Create(full);
            var id3 = (TagLib.Id3v2.Tag)tagFile.GetTag(TagLib.TagTypes.Id3v2, true);
            id3.Lyrics = embeddedLyrics;
            tagFile.Save();
        }
        return full;
    }

    [Fact]
    public async Task A_compilation_asks_for_the_song_by_its_own_artist()
    {
        Track("Bessie Smith", "Various Artists", isCompilation: true);

        var lyrics = await Lyrics();

        Assert.Equal("Gee, but it's hard to love someone", lyrics?.PlainLyrics);
        Assert.Equal(["Bessie Smith"], _artistsAsked);
    }

    [Fact]
    public async Task An_ordinary_album_asks_by_the_album_artist_first_then_the_track_artist()
    {
        Track("Bessie Smith", "Bessie Smith & Her Band", isCompilation: false);

        var lyrics = await Lyrics();

        Assert.NotNull(lyrics);
        Assert.Equal(["Bessie Smith & Her Band", "Bessie Smith"], _artistsAsked);
    }

    [Fact]
    public async Task The_same_artist_is_asked_once()
    {
        Track("bessie smith", "Bessie Smith", isCompilation: false);

        await Lyrics();

        Assert.Single(_artistsAsked);
    }

    [Fact]
    public async Task A_lrc_file_beside_the_song_comes_first_and_is_synced()
    {
        var song = Wav("05 - Downhearted Blues.wav");
        await File.WriteAllTextAsync(Path.Combine(_root, "05 - Downhearted Blues.LRC"),
            "[ar:Bessie Smith]\n[ti:Downhearted Blues]\n[00:12.50]Gee, but it's hard to love someone\n[00:18.00]When that someone don't love you\n");
        Track("Bessie Smith", "Various Artists", isCompilation: true, filePath: song);

        var lyrics = await Lyrics();

        Assert.NotNull(lyrics);
        Assert.True(lyrics.IsSynced);
        Assert.StartsWith("[ar:Bessie Smith]", lyrics.SyncedLyrics);
        Assert.Equal("Gee, but it's hard to love someone\nWhen that someone don't love you", lyrics.PlainLyrics);
        Assert.Equal(LocalLyricsReader.SidecarSource, lyrics.ProviderName);
        Assert.Empty(_artistsAsked);
    }

    [Fact]
    public async Task Lyrics_in_the_songs_tags_are_used_when_there_is_no_lrc_file()
    {
        var song = Wav("05 - Downhearted Blues.wav", embeddedLyrics: "[Verse 1]\nGee, but it's hard to love someone");
        Track("Bessie Smith", "Various Artists", isCompilation: true, filePath: song);

        var lyrics = await Lyrics();

        Assert.NotNull(lyrics);
        Assert.False(lyrics.IsSynced);
        Assert.Equal("[Verse 1]\nGee, but it's hard to love someone", lyrics.PlainLyrics);
        Assert.Equal(LocalLyricsReader.EmbeddedSource, lyrics.ProviderName);
        Assert.Empty(_artistsAsked);
    }

    [Fact]
    public async Task Synced_lyrics_in_the_tags_are_read_as_synced()
    {
        var song = Wav("05 - Downhearted Blues.wav", embeddedLyrics: "[00:12.50]Gee, but it's hard to love someone");
        Track("Bessie Smith", "Various Artists", isCompilation: true, filePath: song);

        var lyrics = await Lyrics();

        Assert.True(lyrics?.IsSynced);
        Assert.Equal("Gee, but it's hard to love someone", lyrics?.PlainLyrics);
    }

    [Fact]
    public async Task A_song_with_nothing_local_falls_back_to_the_providers()
    {
        var song = Wav("05 - Downhearted Blues.wav");
        Track("Bessie Smith", "Various Artists", isCompilation: true, filePath: song);

        var lyrics = await Lyrics();

        Assert.Equal("LRClib", lyrics?.ProviderName);
    }

    [Fact]
    public async Task A_missing_file_falls_back_to_the_providers()
    {
        Track("Bessie Smith", "Various Artists", isCompilation: true, filePath: Path.Combine(_root, "gone.mp3"));

        var lyrics = await Lyrics();

        Assert.Equal("LRClib", lyrics?.ProviderName);
    }

    [Fact]
    public async Task A_track_the_profile_cannot_open_has_no_lyrics()
    {
        _repository.GetTrackByIdAsync(_trackId, Arg.Any<MusicAccessFilter>()).Returns((Track?)null);

        var lyrics = await Lyrics();

        Assert.Null(lyrics);
        Assert.Empty(_artistsAsked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData("[ar:Someone]\n[00:01.00]\n[00:05.00]")]
    public void Text_with_no_words_is_no_lyrics(string text)
    {
        Assert.Null(LyricsText.From(text, "test"));
    }
}
