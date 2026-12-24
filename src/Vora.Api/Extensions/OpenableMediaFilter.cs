using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Media;

namespace Vora.Api.Extensions;

public sealed class OpenableMediaFilter(string routeKey) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var access = http.User.GetMediaAccessFilter();
        if (access.LimitsAnyTitle()
            && http.Request.RouteValues.TryGetValue(routeKey, out var raw)
            && Guid.TryParse(raw?.ToString(), out var mediaItemId)
            && !await http.RequestServices.GetRequiredService<IMediaAccessGuard>().CanOpenAsync(mediaItemId, access))
        {
            return Results.NotFound(new { Message = "Media item not found." });
        }

        return await next(context);
    }
}

public static class OpenableMediaExtensions
{
    public static TBuilder RequireOpenableMedia<TBuilder>(this TBuilder builder, string routeKey = "id")
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(new OpenableMediaFilter(routeKey));
}
