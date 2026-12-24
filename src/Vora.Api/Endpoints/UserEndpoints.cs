using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Auth;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public class UpdateUserDto
{
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public string? NewPassword { get; set; }
    public bool? EmailNotifyOnRequestAvailable { get; set; }
}

public class UpdateUserAccessDto
{
    public bool HasAllLibraryAccess { get; set; }
    public List<Guid> AllowedLibraryIds { get; set; } = new();
    public bool CanRequestMedia { get; set; }
    public AccountRequestApproval? RequestApproval { get; set; }
    public bool AutoApproveRequests { get; set; }
    public bool EnableAiRecommendations { get; set; }
    public bool HasAllIptvAccess { get; set; }
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();
    public bool CanRecordLiveTv { get; set; }
    public long DvrStorageQuotaBytes { get; set; }
    public bool CanTimeshiftIptv { get; set; }
    public bool CanAddCustomPodcastFeeds { get; set; }
    public bool CanUseDiscover { get; set; } = true;
    public bool CanUseReleaseCalendar { get; set; } = true;
}

public class SetAccountPasswordDto
{
    public string NewPassword { get; set; } = string.Empty;
}

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder routes)
    {
        MapClientEndpoints(routes);
        MapAdminEndpoints(routes);
        return routes;
    }

    private static void MapClientEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/users").WithTags("Users").RequireAuthorization()
            .AddEndpointFilter<AccountOwnershipFilter>();

        group.MapGet("/{userId:guid}", GetUserAsync)
            .WithName("GetUserAccount")
            .Produces<UserVM>(StatusCodes.Status200OK);

        group.MapGet("/{userId:guid}/play-history", GetPlayHistoryAsync)
            .Produces<PlayHistoryPageVM>(StatusCodes.Status200OK);

        group.MapPut("/{userId:guid}", UpdateUserAsync)
            .WithName("UpdateUserAccount")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<UpdateUserResponse>(StatusCodes.Status200OK);
    }

    private static void MapAdminEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/users").WithTags("Users (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetAllUsersAsync)
            .Produces<List<UserVM>>(StatusCodes.Status200OK);

        // An admin adding an account directly, whatever the registration mode.
        group.MapPost("/", CreateUserAsync)
            .WithName("AdminCreateUser")
            .Produces<AdminCreateUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{userId:guid}/access", UpdateUserAccessAsync);

        group.MapPost("/{userId:guid}/disable", (Guid userId, ClaimsPrincipal user, IAccountAdminManager manager) => SetDisabledAsync(userId, true, user, manager))
            .WithName("DisableUserAccount")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{userId:guid}/enable", (Guid userId, ClaimsPrincipal user, IAccountAdminManager manager) => SetDisabledAsync(userId, false, user, manager))
            .WithName("EnableUserAccount")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{userId:guid}", DeleteAccountAsync)
            .WithName("DeleteUserAccount")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{userId:guid}/password", SetPasswordAsync)
            .WithName("SetUserAccountPassword")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{userId:guid}/password-reset-email", SendPasswordResetAsync)
            .WithName("SendUserAccountPasswordReset")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> SetDisabledAsync(Guid userId, bool disabled, ClaimsPrincipal user, IAccountAdminManager manager)
    {
        var callingAccountId = user.GetAccountId();
        if (callingAccountId is null)
        {
            return Results.Forbid();
        }

        return AccountActionResult(await manager.SetDisabledAsync(userId, callingAccountId.Value, disabled));
    }

    private static async Task<IResult> DeleteAccountAsync(Guid userId, ClaimsPrincipal user, IAccountAdminManager manager)
    {
        var callingAccountId = user.GetAccountId();
        if (callingAccountId is null)
        {
            return Results.Forbid();
        }

        return AccountActionResult(await manager.DeleteAsync(userId, callingAccountId.Value));
    }

    private static async Task<IResult> SetPasswordAsync(Guid userId, [FromBody] SetAccountPasswordDto request, IAccountAdminManager manager) =>
        AccountActionResult(await manager.SetPasswordAsync(userId, request.NewPassword));

    private static async Task<IResult> SendPasswordResetAsync(Guid userId, IAccountAdminManager manager, HttpContext httpContext, CancellationToken cancellationToken)
    {
        var origin = $"{httpContext.Request.Scheme}://{httpContext.Request.Host.Value}";
        return AccountActionResult(await manager.SendPasswordResetAsync(userId, origin, cancellationToken));
    }

    private static IResult AccountActionResult(AccountActionOutcome outcome) => outcome switch
    {
        AccountActionOutcome.Done => Results.NoContent(),
        AccountActionOutcome.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Account not found"),
        AccountActionOutcome.OwnAccount => Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Not your own account", detail: "You can't turn off or delete the account you're signed in with."),
        AccountActionOutcome.PasswordTooShort => Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Password too short", detail: $"Password must be at least {AccountAdminManager.MinPasswordLength} characters."),
        AccountActionOutcome.EmailOff => Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Email is off", detail: "Email isn't set up on this server, so a reset link can't be sent. Set a new password instead."),
        _ => Results.Problem(statusCode: StatusCodes.Status400BadRequest)
    };

    private static async Task<IResult> CreateUserAsync([FromBody] AdminCreateUserRequest request, IAuthManager authManager)
    {
        var result = request.SsoOnly
            ? await authManager.CreatePasswordlessUserAsAdminAsync(request.Email, request.DisplayName, request.AccessTemplateId)
            : await authManager.CreateUserAsAdminAsync(request.Email, request.Password, request.DisplayName, request.AccessTemplateId);
        return result.Outcome switch
        {
            AdminCreateUserOutcome.Created when result.UserId is Guid id => Results.Ok(new AdminCreateUserResponse { Id = id }),
            AdminCreateUserOutcome.EmailInUse => Results.Problem(detail: result.Error, statusCode: StatusCodes.Status409Conflict),
            _ => Results.Problem(detail: result.Error, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    private static async Task<IResult> GetAllUsersAsync(IUserManager manager)
    {
        var users = await manager.GetAllUsersAsync();
        return Results.Ok(users);
    }

    private static async Task<IResult> GetUserAsync(Guid userId, IUserManager manager)
    {
        var user = await manager.GetUserAccountAsync(userId);
        return user != null ? Results.Ok(user) : Results.NotFound();
    }

    private static async Task<IResult> GetPlayHistoryAsync(
        Guid userId,
        [FromQuery] Guid? profileId,
        [FromQuery] int page,
        [FromQuery] int pageSize,
        [FromQuery] string? search,
        [FromQuery] string? typeFilter,
        IUserManager manager)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 25;

        var result = await manager.GetUserPlayHistoryAsync(userId, profileId, page, pageSize, search ?? string.Empty, typeFilter ?? "All");
        return Results.Ok(new PlayHistoryPageVM { Data = result.Data, Total = result.Total });
    }

    private static async Task<IResult> UpdateUserAsync(Guid userId, [FromBody] UpdateUserDto request, ClaimsPrincipal user, IUserManager manager, IAuthManager authManager, HttpContext httpContext)
    {
        var callingAccountId = user.GetAccountId();
        if (callingAccountId is null)
        {
            return Results.Forbid();
        }

        var callerIsAdmin = user.IsAdmin();
        if (!callerIsAdmin && callingAccountId.Value != userId)
        {
            return Results.Forbid();
        }

        var origin = $"{httpContext.Request.Scheme}://{httpContext.Request.Host.Value}";

        EmailChangeRequestResult emailResult;
        try
        {
            emailResult = await authManager.ChangeEmailAsync(userId, callingAccountId.Value, callerIsAdmin, request.Email, origin);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }

        if (emailResult == EmailChangeRequestResult.AlreadyInUse)
        {
            return Results.Conflict(new { Message = "That email address is already in use." });
        }
        if (emailResult == EmailChangeRequestResult.Invalid)
        {
            return Results.BadRequest(new { Message = "A valid email address is required." });
        }

        try
        {
            await manager.UpdateUserAccountAsync(userId, callingAccountId.Value, callerIsAdmin, request.DisplayName, request.NewPassword, request.EmailNotifyOnRequestAvailable);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }

        return Results.Ok(new UpdateUserResponse { EmailVerificationSent = emailResult == EmailChangeRequestResult.VerificationSent });
    }

    private static async Task<IResult> UpdateUserAccessAsync(Guid userId, [FromBody] UpdateUserAccessDto request, IUserManager manager)
    {
        await manager.UpdateUserAccessAsync(
            userId,
            request.HasAllLibraryAccess,
            request.AllowedLibraryIds,
            request.CanRequestMedia,
            request.RequestApproval,
            request.AutoApproveRequests,
            request.EnableAiRecommendations,
            request.HasAllIptvAccess,
            request.AllowedIptvPlaylistIds,
            request.CanRecordLiveTv,
            request.DvrStorageQuotaBytes,
            request.CanTimeshiftIptv,
            request.CanAddCustomPodcastFeeds,
            request.CanUseDiscover,
            request.CanUseReleaseCalendar);
        return Results.NoContent();
    }
}
