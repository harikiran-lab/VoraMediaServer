using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Requests;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Plugins.Interfaces;

namespace Vora.Api.Endpoints;

public class ProviderOptionsRequestDto
{
    public required string ProviderId { get; set; }
    public required string OptionType { get; set; }
    public required string Hostname { get; set; }
    public int Port { get; set; }
    public bool UseSsl { get; set; }
    public required string ApiKey { get; set; }
    public string UrlBase { get; set; } = string.Empty;
}

public static class RequestEndpoints
{
    public static IEndpointRouteBuilder MapRequestEndpoints(this IEndpointRouteBuilder routes)
    {
        MapClientEndpoints(routes);
        MapAdminEndpoints(routes);
        return routes;
    }

    private static void MapClientEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/requests").WithTags("Requests").RequireAuthorization();

        group.MapGet("/status", GetRequestStatusAsync)
            .WithName("GetRequestStatus")
            .Produces<RequestStatusVM>(StatusCodes.Status200OK);
    }

    private static void MapAdminEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/requests").WithTags("Requests (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetAllRequestsAsync)
            .Produces<IEnumerable<MediaRequestVM>>(StatusCodes.Status200OK);
        group.MapGet("/pending-count", GetPendingCountAsync)
            .Produces<RequestQueueCountVM>(StatusCodes.Status200OK);
        group.MapPut("/{id:guid}/approve", ApproveRequestAsync);
        group.MapDelete("/{id:guid}", DeleteRequestAsync);

        var serversGroup = group.MapGroup("/servers");
        serversGroup.MapGet("/", GetServersAsync)
            .Produces<IEnumerable<RequestServerVM>>(StatusCodes.Status200OK);
        serversGroup.MapPost("/", AddServerAsync)
            .Produces<RequestServerVM>(StatusCodes.Status200OK);
        serversGroup.MapPost("/options", GetProviderOptionsAsync)
            .Produces<IEnumerable<ProviderOptionDto>>(StatusCodes.Status200OK);
        serversGroup.MapPut("/{id:guid}", UpdateServerAsync);
        serversGroup.MapDelete("/{id:guid}", DeleteServerAsync);
    }

    private static async Task<IResult> GetAllRequestsAsync(IRequestManager manager) =>
        Results.Ok(await manager.GetAllRequestsAsync());

    private static async Task<IResult> GetPendingCountAsync(IRequestManager manager) =>
        Results.Ok(new RequestQueueCountVM { Pending = await manager.GetPendingCountAsync() });

    private static async Task<IResult> GetRequestStatusAsync([FromQuery] string externalId, [FromQuery] string type, ClaimsPrincipal user, IRequestManager manager)
    {
        var status = await manager.GetRequestStatusAsync(externalId, type, await user.GetMediaViewerAsync(manager));
        return Results.Ok(new RequestStatusVM { Status = status });
    }

    private static async Task<IResult> ApproveRequestAsync(Guid id, [FromQuery] int? profileId, IRequestManager manager)
    {
        var success = await manager.ApproveRequestAsync(id, null, profileId);
        return success
            ? Results.Ok()
            : Results.BadRequest(new { Message = "Failed to send request to the external server. Check your plugin settings." });
    }

    private static async Task<IResult> DeleteRequestAsync(Guid id, IRequestManager manager)
    {
        await manager.DeleteRequestAsync(id);
        return Results.NoContent();
    }

    private static async Task<IResult> GetServersAsync(IRequestManager manager) =>
        Results.Ok(await manager.GetAllServersAsync());

    private static async Task<IResult> AddServerAsync([FromBody] SaveRequestServerDto dto, IRequestManager manager)
    {
        var created = await manager.AddServerAsync(dto);
        return Results.Ok(RequestServerVM.FromEntity(created));
    }

    private static async Task<IResult> GetProviderOptionsAsync([FromBody] ProviderOptionsRequestDto req, IRequestManager manager)
    {
        try
        {
            var options = await manager.GetProviderOptionsAsync(
                req.ProviderId,
                req.OptionType,
                req.Hostname,
                req.Port,
                req.UseSsl,
                req.UrlBase,
                req.ApiKey);
            return Results.Ok(options);
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { ex.Message });
        }
    }

    private static async Task<IResult> UpdateServerAsync(Guid id, [FromBody] SaveRequestServerDto dto, IRequestManager manager)
    {
        await manager.UpdateServerAsync(id, dto);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteServerAsync(Guid id, IRequestManager manager)
    {
        await manager.DeleteServerAsync(id);
        return Results.NoContent();
    }
}
