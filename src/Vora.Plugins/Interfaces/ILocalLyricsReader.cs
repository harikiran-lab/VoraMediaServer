using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface ILocalLyricsReader
{
    Task<LyricsResult?> ReadAsync(string audioFilePath, CancellationToken cancellationToken);
}
