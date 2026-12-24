using System.Security.Claims;
using Vora.Application.Media;
using Vora.Application.Requests;

namespace Vora.Api.Extensions;

public static class MediaViewerExtensions
{
    public static async Task<MediaViewer> GetMediaViewerAsync(this ClaimsPrincipal user, IRequestManager requests)
    {
        var canRequest = user.IsAdmin() || user.GetAccountId() is Guid accountId && await requests.CanRequestAsync(accountId);
        return new MediaViewer(user.GetMediaAccessFilter(), canRequest);
    }
}
