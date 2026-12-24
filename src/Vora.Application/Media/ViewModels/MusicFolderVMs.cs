namespace Vora.Application.Media.ViewModels;

public class MusicFolderVM
{
    public Guid? LibraryId { get; set; }
    public string Path { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int TotalTrackCount { get; set; }
    public List<MusicFolderEntryVM> Folders { get; set; } = new();
    public int TrackCount { get; set; }
    public List<ArtistTrackVM> Tracks { get; set; } = new();
}

public class MusicFolderEntryVM
{
    public Guid LibraryId { get; set; }
    public string Path { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int TrackCount { get; set; }
    public string? ArtworkUrl { get; set; }
}
