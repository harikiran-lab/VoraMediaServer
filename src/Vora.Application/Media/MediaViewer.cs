namespace Vora.Application.Media;

public sealed record MediaViewer(MediaAccessFilter Access, bool CanRequest)
{
    public static readonly MediaViewer Everyone = new(MediaAccessFilter.Everything, true);
}
