using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Vora.Application.Auth.Dtos;
using Vora.Application.Email;
using Vora.Application.Logging;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Auth;

public enum PasswordResetResult
{
    Success,
    InvalidToken,
    PasswordRejected
}

public enum EmailChangeRequestResult
{
    Unchanged,
    AppliedDirectly,
    VerificationSent,
    AlreadyInUse,
    Invalid
}

public enum EmailChangeConfirmResult
{
    Success,
    InvalidToken,
    AlreadyInUse
}

public class PasswordSignInDisabledException() : Exception("Password sign-in is turned off on this server. Use one of its sign-in providers.");

public class AccountDisabledException() : Exception("This account is turned off. Ask the server's admin to turn it back on.");

public interface IAuthManager
{
    Task<(bool IsClaimed, RegistrationMode Mode)> GetSetupStatusAsync();
    Task<AuthResponseDto> ClaimServerAsync(string email, string password, string displayName, string? serverName = null);
    Task<AuthResponseDto?> LoginAsync(string email, string password);
    Task<Guid?> VerifyCredentialsAsync(string email, string password);
    bool IsSignInLocked(string identifier);
    void ClearSignInFailures(string identifier);
    Task<AuthResponseDto?> SignInExternalAsync(Guid userId);
    Task<User> CreateExternalUserAsync(string email, string displayName, bool isAdmin);
    Task<AdminCreateUserResult> CreatePasswordlessUserAsAdminAsync(string email, string displayName, Guid? accessTemplateId = null);
    Task<ProfileTokenResult> GenerateProfileTokenAsync(Guid accountId, Guid profileId, string? pin = null);
    Task<AuthResponseDto> RegisterAsync(string email, string password, string displayName, string? secretCode, string? inviteToken = null);
    Task<AdminCreateUserResult> CreateUserAsAdminAsync(string email, string password, string displayName, Guid? accessTemplateId = null);
    Task<string> IssueRefreshTokenAsync(Guid accountId, string? deviceId, AuthSignInMethod method = AuthSignInMethod.Password);
    Task<AuthResponseDto?> RefreshAsync(string refreshToken, Guid? profileId, string? deviceId);
    Task RevokeRefreshTokenAsync(string refreshToken);
    Task<string> GenerateInviteCodeAsync();
    Task RequestPasswordResetAsync(string email, string requestOriginFallback, CancellationToken cancellationToken = default);
    Task<PasswordResetResult> ConfirmPasswordResetAsync(string token, string newPassword, CancellationToken cancellationToken = default);
    Task<EmailChangeRequestResult> ChangeEmailAsync(Guid userId, Guid callingAccountId, bool callerIsAdmin, string newEmail, string requestOriginFallback, CancellationToken cancellationToken = default);
    Task<EmailChangeConfirmResult> ConfirmEmailChangeAsync(string token, CancellationToken cancellationToken = default);
}

public class AuthManager(
    IUserRepository repository,
    ISystemSettingsRepository settingsRepo,
    IOptions<JwtOptions> jwtOptions,
    IEmailService emailService,
    IInvitationManager invitationManager,
    IClientDefaultsManager clientDefaults,
    IAccessTemplateManager accessTemplates,
    IMemoryCache memoryCache,
    ILogger<AuthManager> logger) : IAuthManager
{
    private const int AccountTokenLifetimeHours = 2;
    private const int MaxServerNameLength = 100;
    private const int ProfileTokenLifetimeDays = 7;
    private const int RefreshTokenLifetimeDays = 90;
    private const int InviteCodeLifetimeMinutes = 30;
    private const int PasswordResetTicketLifetimeMinutes = 60;
    private const int EmailChangeTicketLifetimeMinutes = 60;
    private const int PasswordResetRequestsPerHour = 3;
    private const int MinPasswordLength = 8;
    private const string PasswordResetThrottlePrefix = "pwreset:throttle:";

    private const int MaxLoginFailures = 5;
    private const int LoginFailureWindowMinutes = 15;
    private const int LoginLockoutMinutes = 5;
    private const string LoginFailPrefix = "login:fail:";
    private const string LoginLockPrefix = "login:lock:";

    private const int InvitePinLength = 4;

    public async Task<(bool IsClaimed, RegistrationMode Mode)> GetSetupStatusAsync()
    {
        var isClaimed = await repository.HasAdminUserAsync();
        var settings = await settingsRepo.GetSettingsAsync();
        return (isClaimed, settings.RegistrationMode);
    }

    public async Task<string> GenerateInviteCodeAsync()
    {
        try
        {
            var code = GeneratePin(InvitePinLength);

            var ticket = new RegistrationTicket
            {
                SecretCode = code,
                ExpiresAt = DateTime.UtcNow.AddMinutes(InviteCodeLifetimeMinutes)
            };

            await repository.CreateRegistrationTicketAsync(ticket);
            return code;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to generate invite code.");
            throw;
        }
    }

    public async Task<AuthResponseDto> RegisterAsync(string email, string password, string displayName, string? secretCode, string? inviteToken = null)
    {
        EnsurePasswordMeetsPolicy(password);
        await EnsurePasswordSignInOpenAsync();
        var normalizedEmail = email.Trim().ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(inviteToken))
        {
            var invitation = await invitationManager.ValidateTokenAsync(inviteToken);
            if (invitation is null)
            {
                throw new InvalidOperationException("Invitation is invalid or has expired.");
            }

            if (!string.Equals(invitation.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The email address must match the address the invitation was sent to.");
            }

            var existingUserByInvite = await repository.GetUserWithProfilesByEmailAsync(normalizedEmail);
            if (existingUserByInvite != null)
            {
                throw new InvalidOperationException("Email is already registered.");
            }

            var invitedUser = BuildUser(normalizedEmail, password, displayName, isAdmin: false);
            try
            {
                await AddNewUserAsync(invitedUser, invitation.AccessTemplateId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to register an invited user");
                throw;
            }

            await invitationManager.ConsumeAsync(invitation.TokenHash);
            return BuildAuthResponse(invitedUser);
        }

        var status = await GetSetupStatusAsync();

        if (status.Mode == RegistrationMode.Disabled)
        {
            throw new InvalidOperationException("Registration is currently disabled by the server administrator.");
        }

        if (status.Mode == RegistrationMode.Invitation)
        {
            throw new InvalidOperationException("Registration is invitation-only on this server. Ask the administrator to send you an email invitation.");
        }

        if (status.Mode == RegistrationMode.SecretWord)
        {
            if (string.IsNullOrWhiteSpace(secretCode))
            {
                throw new InvalidOperationException("A secret invite code is required to register.");
            }

            var ticket = await repository.GetRegistrationTicketAsync(secretCode);
            if (ticket == null || ticket.ExpiresAt < DateTime.UtcNow)
            {
                throw new InvalidOperationException("Invalid or expired invite code.");
            }

            await repository.DeleteRegistrationTicketAsync(ticket);
        }

        var existingUser = await repository.GetUserWithProfilesByEmailAsync(normalizedEmail);
        if (existingUser != null)
        {
            throw new InvalidOperationException("Email is already registered.");
        }

        var user = BuildUser(normalizedEmail, password, displayName, isAdmin: false);
        try
        {
            await AddNewUserAsync(user);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to register a user");
            throw;
        }

        return BuildAuthResponse(user);
    }

    // An admin adding someone directly: no invite, and not subject to the
    // registration mode, which governs who may sign THEMSELVES up. The account
    // gets the same defaults and first profile a self-registered one does.
    public async Task<AdminCreateUserResult> CreateUserAsAdminAsync(string email, string password, string displayName, Guid? accessTemplateId = null)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        var name = (displayName ?? string.Empty).Trim();

        if (normalizedEmail.Length == 0 || !normalizedEmail.Contains('@')) return AdminCreateUserResult.Invalid("Enter a valid email address.");
        if (name.Length == 0) return AdminCreateUserResult.Invalid("Enter a name.");
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
        {
            return AdminCreateUserResult.Invalid($"The password must be at least {MinPasswordLength} characters.");
        }

        if (await repository.GetUserWithProfilesByEmailAsync(normalizedEmail) != null)
        {
            return AdminCreateUserResult.EmailInUse;
        }

        if (!await IsPasswordSignInEnabledAsync())
        {
            return AdminCreateUserResult.Invalid("Password sign-in is turned off on this server. Add the person without a password so they sign in with a provider.");
        }

        var user = BuildUser(normalizedEmail, password, name, isAdmin: false);
        await AddNewUserAsync(user, accessTemplateId);
        logger.LogInformation("Admin created account {UserId}", user.Id);
        return AdminCreateUserResult.Created(user.Id);
    }

    public async Task<AdminCreateUserResult> CreatePasswordlessUserAsAdminAsync(string email, string displayName, Guid? accessTemplateId = null)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        var name = (displayName ?? string.Empty).Trim();

        if (normalizedEmail.Length == 0 || !normalizedEmail.Contains('@')) return AdminCreateUserResult.Invalid("Enter a valid email address.");
        if (name.Length == 0) return AdminCreateUserResult.Invalid("Enter a name.");

        if (await repository.GetUserWithProfilesByEmailAsync(normalizedEmail) != null)
        {
            return AdminCreateUserResult.EmailInUse;
        }

        var user = BuildUser(normalizedEmail, GenerateUnusablePassword(), name, isAdmin: false, hasPassword: false);
        await AddNewUserAsync(user, accessTemplateId);
        logger.LogInformation("Admin created account {UserId} without a password", user.Id);
        return AdminCreateUserResult.Created(user.Id);
    }

    public async Task<User> CreateExternalUserAsync(string email, string displayName, bool isAdmin)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var name = string.IsNullOrWhiteSpace(displayName) ? normalizedEmail.Split('@')[0] : displayName.Trim();

        var user = isAdmin
            ? BuildUser(normalizedEmail, GenerateUnusablePassword(), name, isAdmin: true, canRequestMedia: true, canTimeshiftIptv: true, canAddCustomPodcastFeeds: true, canRecordLiveTv: true, hasPassword: false)
            : BuildUser(normalizedEmail, GenerateUnusablePassword(), name, isAdmin: false, hasPassword: false);

        await AddNewUserAsync(user);
        logger.LogInformation("Created account {UserId} from an external sign-in", user.Id);
        return user;
    }

    public async Task<AuthResponseDto?> SignInExternalAsync(Guid userId)
    {
        var user = await repository.GetUserByIdAsync(userId);
        if (user?.DisabledAt is not null)
        {
            logger.LogWarning("Sign-in refused for account {UserId}: the account is turned off", user.Id);
            return null;
        }
        return user is null ? null : BuildAuthResponse(user);
    }

    public async Task<AuthResponseDto> ClaimServerAsync(string email, string password, string displayName, string? serverName = null)
    {
        EnsurePasswordMeetsPolicy(password);
        var status = await GetSetupStatusAsync();
        if (status.IsClaimed)
        {
            throw new InvalidOperationException("Server is already claimed.");
        }

        var admin = BuildUser(email, password, displayName, isAdmin: true, canRequestMedia: true, canTimeshiftIptv: true, canAddCustomPodcastFeeds: true, canRecordLiveTv: true);
        try
        {
            await AddNewUserAsync(admin);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to claim the server");
            throw;
        }

        var trimmedName = serverName?.Trim();
        if (!string.IsNullOrEmpty(trimmedName))
        {
            var settings = await settingsRepo.GetSettingsForUpdateAsync();
            settings.ServerName = trimmedName.Length > MaxServerNameLength ? trimmedName[..MaxServerNameLength] : trimmedName;
            await settingsRepo.SaveChangesAsync();
        }

        return BuildAuthResponse(admin);
    }

    public async Task<AuthResponseDto?> LoginAsync(string email, string password)
    {
        var user = await AuthenticateAsync(email, password);
        if (user is null)
        {
            return null;
        }

        if (user.DisabledAt is not null)
        {
            logger.LogWarning("Sign-in refused for account {UserId}: the account is turned off", user.Id);
            throw new AccountDisabledException();
        }

        if (!user.IsAdmin && !await IsPasswordSignInEnabledAsync())
        {
            throw new PasswordSignInDisabledException();
        }

        return BuildAuthResponse(user);
    }

    public async Task<Guid?> VerifyCredentialsAsync(string email, string password)
    {
        var user = await AuthenticateAsync(email, password);
        return user is { DisabledAt: null } ? user.Id : null;
    }

    public bool IsSignInLocked(string identifier) =>
        memoryCache.TryGetValue(LoginLockPrefix + identifier.Trim().ToLowerInvariant(), out _);

    public void ClearSignInFailures(string identifier) =>
        memoryCache.Remove(LoginFailPrefix + identifier.Trim().ToLowerInvariant());

    private async Task<bool> IsPasswordSignInEnabledAsync()
    {
        var settings = await settingsRepo.GetSettingsAsync();
        return settings?.PasswordSignInEnabled ?? true;
    }

    private async Task EnsurePasswordSignInOpenAsync()
    {
        if (!await IsPasswordSignInEnabledAsync())
        {
            throw new InvalidOperationException("Password sign-in is turned off on this server, so an account with a password cannot be created. Use one of its sign-in providers.");
        }
    }

    private async Task<User?> AuthenticateAsync(string email, string password)
    {
        var key = email.Trim().ToLowerInvariant();
        // A failed sign-in says why in the server log, so an admin can tell a
        // mistyped email from a wrong password: the client only ever gets a
        // bare 401. The log never holds the email that was typed (no log
        // message carries an address; CodeQL cs/exposure-of-sensitive-
        // information) nor the password; a known account is named by its id.
        if (memoryCache.TryGetValue(LoginLockPrefix + key, out _))
        {
            logger.LogWarning("Sign-in refused: locked out after {MaxFailures} failed attempts", MaxLoginFailures);
            return null;
        }

        var user = await repository.GetUserWithProfilesByEmailAsync(email);
        if (user == null || !user.HasPassword || !VerifyPassword(password, user.PasswordHash))
        {
            if (user == null)
            {
                logger.LogWarning("Sign-in failed: no account has that email");
            }
            else if (!user.HasPassword)
            {
                logger.LogWarning("Sign-in failed for account {UserId}: the account has no password and signs in with a provider", user.Id);
            }
            else
            {
                logger.LogWarning("Sign-in failed for account {UserId}: wrong password ({PasswordLength} characters)", user.Id, password.Length);
            }
            RegisterFailedLogin(key);
            return null;
        }

        memoryCache.Remove(LoginFailPrefix + key);
        return user;
    }

    private void RegisterFailedLogin(string key)
    {
        var failKey = LoginFailPrefix + key;
        var attempts = memoryCache.TryGetValue<int>(failKey, out var n) ? n + 1 : 1;

        if (attempts >= MaxLoginFailures)
        {
            memoryCache.Set(LoginLockPrefix + key, true, TimeSpan.FromMinutes(LoginLockoutMinutes));
            memoryCache.Remove(failKey);
        }
        else
        {
            memoryCache.Set(failKey, attempts, TimeSpan.FromMinutes(LoginFailureWindowMinutes));
        }
    }

    public async Task<ProfileTokenResult> GenerateProfileTokenAsync(Guid accountId, Guid profileId, string? pin = null)
    {
        var profile = await repository.GetProfileWithUserAsync(accountId, profileId);
        if (profile == null)
        {
            return ProfileTokenResult.NotFound();
        }

        if (ProfilePin.IsSet(profile.PinHash) && !ProfilePin.Verify(profile.PinHash, pin))
        {
            return ProfileTokenResult.PinRejected(string.IsNullOrEmpty(pin));
        }

        var userAccount = profile.User;
        if (userAccount.DisabledAt is not null)
        {
            return ProfileTokenResult.NotFound();
        }

        var isServerAdmin = userAccount.IsAdmin && profile.IsAdmin;
        var effectiveHasAllAccess = userAccount.HasAllLibraryAccess && profile.HasAllLibraryAccess;
        var effectiveAllowedLibs = ResolveEffectiveLibraries(userAccount, profile, effectiveHasAllAccess);
        var hasAllRatings = profile.AllowedMovieRatings.Count == 0
            && profile.AllowedTvRatings.Count == 0
            && profile.AllowedMusicRatings.Count == 0;
        var schedulesJson = JsonSerializer.Serialize(profile.AccessSchedules.Select(s => new
        {
            dayOfWeek = s.DayOfWeek,
            startTime = s.StartTime,
            endTime = s.EndTime
        }));

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, profile.Id.ToString()),
            new("accountId", accountId.ToString()),
            new("isAdmin", isServerAdmin.ToString()),
            new("stamp", userAccount.SecurityStamp),
            new("profileStamp", profile.SecurityStamp),
            new("hasAllLibraryAccess", effectiveHasAllAccess.ToString()),
            new("accessSchedules", schedulesJson),
            new("hasAllRatings", hasAllRatings.ToString()),
            new("blockUnrated", profile.BlockUnratedContent.ToString()),
            new("canTimeshiftIptv", userAccount.CanTimeshiftIptv.ToString()),
            new("canRecordLiveTv", Vora.Application.Iptv.LiveTvPermissions.CanRecord(userAccount, profile).ToString()),
            new("canAddCustomPodcastFeeds", ((userAccount.IsAdmin || userAccount.CanAddCustomPodcastFeeds) && (profile.IsAdmin || profile.CanAddCustomPodcastFeeds)).ToString()),
            new("canUseDiscover", (userAccount.IsAdmin || userAccount.CanUseDiscover).ToString()),
            new("canUseReleaseCalendar", (userAccount.IsAdmin || userAccount.CanUseReleaseCalendar).ToString())
        };

        if (!effectiveHasAllAccess)
        {
            claims.AddRange(effectiveAllowedLibs.Select(libId => new Claim("allowedLibrary", libId.ToString())));
        }

        if (!hasAllRatings)
        {
            claims.AddRange(profile.AllowedMovieRatings.Select(r => new Claim("allowedMovieRating", r)));
            claims.AddRange(profile.AllowedTvRatings.Select(r => new Claim("allowedTvRating", r)));
            claims.AddRange(profile.AllowedMusicRatings.Select(r => new Claim("allowedMusicRating", r)));
        }

        return ProfileTokenResult.Issued(CreateToken(claims, TimeSpan.FromDays(ProfileTokenLifetimeDays)), isServerAdmin);
    }

    public async Task<string> IssueRefreshTokenAsync(Guid accountId, string? deviceId, AuthSignInMethod method = AuthSignInMethod.Password)
    {
        var user = await repository.GetUserByIdAsync(accountId)
            ?? throw new InvalidOperationException("Cannot issue a refresh token for a non-existent account.");

        // A fresh login supersedes this device's previous session. The client
        // discards its refresh token on logout without revoking it server-side,
        // so retire any lingering active token for this account+device instead of
        // leaving it valid until it expires.
        if (!string.IsNullOrEmpty(deviceId))
        {
            await repository.RevokeAuthRefreshTokensForDeviceAsync(accountId, deviceId);
        }

        var token = GenerateRefreshTokenValue();
        await repository.AddAuthRefreshTokenAsync(new AuthRefreshToken
        {
            FamilyId = Guid.NewGuid(),
            UserId = accountId,
            TokenHash = HashToken(token),
            SecurityStamp = user.SecurityStamp,
            DeviceId = deviceId,
            SignInMethod = method,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(RefreshTokenLifetimeDays)
        });

        return token;
    }

    public async Task<AuthResponseDto?> RefreshAsync(string refreshToken, Guid? profileId, string? deviceId)
    {
        var presented = await repository.GetAuthRefreshTokenByHashAsync(HashToken(refreshToken));
        if (presented == null)
        {
            logger.LogInformation("Refresh refused: the refresh token is not one this server issued or it was removed (device {DeviceId})", LogValue.SingleLine(deviceId));
            return null;
        }

        if (presented.ExpiresAt <= DateTime.UtcNow)
        {
            logger.LogInformation("Refresh refused for account {UserId}: its refresh token expired at {ExpiresAt} (device {DeviceId})", presented.UserId, presented.ExpiresAt, LogValue.SingleLine(deviceId));
            return null;
        }

        if (presented.RevokedAt != null)
        {
            return await RefreshAfterUnansweredRotationAsync(presented, profileId, deviceId);
        }

        var user = await AccountThatMayRefreshAsync(presented, deviceId);
        if (user == null)
        {
            return null;
        }

        var replacement = NewRefreshToken(presented, user, deviceId, out var value);
        await repository.AddAuthRefreshTokenAsync(replacement);
        if (!await repository.RetireAuthRefreshTokenAsync(presented.Id, replacement.Id))
        {
            await repository.RetireAuthRefreshTokenAsync(replacement.Id, null);
            var used = await repository.GetAuthRefreshTokenByIdAsync(presented.Id);
            return used == null ? null : await RefreshAfterUnansweredRotationAsync(used, profileId, deviceId);
        }

        return await RefreshedResponseAsync(user, value, profileId);
    }

    private async Task<AuthResponseDto?> RefreshAfterUnansweredRotationAsync(AuthRefreshToken presented, Guid? profileId, string? deviceId)
    {
        var successor = presented.ReplacedById is { } successorId
            ? await repository.GetAuthRefreshTokenByIdAsync(successorId)
            : null;
        if (successor == null || !UnansweredRotation.Explains(presented, successor, deviceId, DateTime.UtcNow))
        {
            logger.LogWarning(
                "Refresh refused for account {UserId}: a refresh token that was already used or signed out was presented again (device {DeviceId}), so every token of that sign-in is revoked",
                presented.UserId, LogValue.SingleLine(deviceId));
            await repository.RevokeAuthRefreshTokenFamilyAsync(presented.FamilyId);
            return null;
        }

        var user = await AccountThatMayRefreshAsync(successor, deviceId);
        if (user == null)
        {
            return null;
        }

        var replacement = NewRefreshToken(successor, user, deviceId, out var value);
        await repository.AddAuthRefreshTokenAsync(replacement);
        if (!await repository.RetireAuthRefreshTokenAsync(successor.Id, null))
        {
            logger.LogWarning(
                "Refresh refused for account {UserId}: two refresh tokens of one sign-in were used at once (device {DeviceId}), so every token of that sign-in is revoked",
                presented.UserId, LogValue.SingleLine(deviceId));
            await repository.RevokeAuthRefreshTokenFamilyAsync(presented.FamilyId);
            return null;
        }

        await repository.SetAuthRefreshTokenReplacementAsync(presented.Id, replacement.Id);
        logger.LogInformation(
            "Refresh for account {UserId} answered again: the device never received the reply to its last refresh (device {DeviceId})",
            presented.UserId, LogValue.SingleLine(deviceId));
        return await RefreshedResponseAsync(user, value, profileId);
    }

    private async Task<User?> AccountThatMayRefreshAsync(AuthRefreshToken token, string? deviceId)
    {
        var user = await repository.GetUserByIdAsync(token.UserId);
        var refusal = RefreshRefusal.For(user, token);
        if (refusal == null && user is { IsAdmin: false } && token.SignInMethod == AuthSignInMethod.Password && !await IsPasswordSignInEnabledAsync())
        {
            refusal = RefreshRefusal.SignInMethodOff;
        }

        if (refusal == null)
        {
            return user;
        }

        logger.LogInformation("Refresh refused for account {UserId}: {Reason} (device {DeviceId})", token.UserId, refusal, LogValue.SingleLine(deviceId));
        await repository.RevokeAuthRefreshTokenFamilyAsync(token.FamilyId);
        return null;
    }

    private static AuthRefreshToken NewRefreshToken(AuthRefreshToken replacing, User user, string? deviceId, out string value)
    {
        value = GenerateRefreshTokenValue();
        var now = DateTime.UtcNow;
        return new AuthRefreshToken
        {
            FamilyId = replacing.FamilyId,
            UserId = user.Id,
            TokenHash = HashToken(value),
            SecurityStamp = user.SecurityStamp,
            DeviceId = deviceId ?? replacing.DeviceId,
            SignInMethod = replacing.SignInMethod,
            CreatedAt = now,
            ExpiresAt = now.AddDays(RefreshTokenLifetimeDays)
        };
    }

    private async Task<AuthResponseDto> RefreshedResponseAsync(User user, string refreshToken, Guid? profileId)
    {
        var response = BuildAuthResponse(user);
        response.RefreshToken = refreshToken;
        if (profileId.HasValue)
        {
            var profileToken = await GenerateProfileTokenAsync(user.Id, profileId.Value);
            response.ProfileToken = profileToken.Token;
            if (profileToken.Succeeded) response.IsAdmin = profileToken.IsServerAdmin;
        }

        return response;
    }

    public async Task RevokeRefreshTokenAsync(string refreshToken)
    {
        var stored = await repository.GetAuthRefreshTokenByHashAsync(HashToken(refreshToken));
        if (stored == null)
        {
            return;
        }

        await repository.RevokeAuthRefreshTokenFamilyAsync(stored.FamilyId);
    }

    private static string GenerateRefreshTokenValue() =>
        Base64UrlEncode(RandomNumberGenerator.GetBytes(48));

    private string GenerateAccountToken(User user)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim("accountId", user.Id.ToString()),
            new Claim("stamp", user.SecurityStamp),
            new Claim("type", "account_level")
        };
        return CreateToken(claims, TimeSpan.FromHours(AccountTokenLifetimeHours));
    }

    private string CreateToken(IEnumerable<Claim> claims, TimeSpan lifetime)
    {
        var jwt = jwtOptions.Value;
        var secret = jwt.SecretKey
            ?? throw new InvalidOperationException("JWT Secret Key is missing from configuration.");
        var issuer = jwt.Issuer
            ?? throw new InvalidOperationException("JWT Issuer is missing from configuration.");
        var audience = jwt.Audience
            ?? throw new InvalidOperationException("JWT Audience is missing from configuration.");
        var key = Encoding.UTF8.GetBytes(secret);
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.Add(lifetime),
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };

        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }

    private AuthResponseDto BuildAuthResponse(User user) => new()
    {
        AccessToken = GenerateAccountToken(user),
        UserId = user.Id,
        DisplayName = user.DisplayName,
        IsAdmin = user.IsAdmin
    };

    private static List<Guid> ResolveEffectiveLibraries(User user, UserProfile profile, bool hasAllAccess)
    {
        if (hasAllAccess)
        {
            return new List<Guid>();
        }

        if (user.HasAllLibraryAccess)
        {
            return profile.AllowedLibraryIds;
        }

        if (profile.HasAllLibraryAccess)
        {
            return user.AllowedLibraryIds;
        }

        return user.AllowedLibraryIds.Intersect(profile.AllowedLibraryIds).ToList();
    }

    private async Task AddNewUserAsync(User user, Guid? accessTemplateId = null)
    {
        if (!user.IsAdmin && await accessTemplates.ForNewAccountAsync(accessTemplateId) is { } template)
        {
            template.ApplyTo(user);
        }

        foreach (var profile in user.Profiles)
        {
            await clientDefaults.ApplyToNewProfileAsync(profile);
        }

        await repository.AddUserAsync(user);
    }

    private static string GenerateUnusablePassword() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static User BuildUser(string email, string password, string displayName, bool isAdmin, bool canRequestMedia = false, bool canTimeshiftIptv = false, bool canAddCustomPodcastFeeds = false, bool canRecordLiveTv = false, bool hasPassword = true)
    {
        var user = new User
        {
            Email = email.ToLower(),
            DisplayName = displayName,
            PasswordHash = HashPassword(password),
            HasPassword = hasPassword,
            IsAdmin = isAdmin,
            CanRequestMedia = canRequestMedia,
            CanTimeshiftIptv = canTimeshiftIptv,
            CanAddCustomPodcastFeeds = canAddCustomPodcastFeeds,
            CanRecordLiveTv = canRecordLiveTv,
        };

        user.Profiles.Add(new UserProfile
        {
            UserId = user.Id,
            Name = displayName,
            User = user,
            IsAdmin = true
        });

        return user;
    }

    public async Task RequestPasswordResetAsync(string email, string requestOriginFallback, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return;

        var normalizedEmail = email.Trim().ToLowerInvariant();

        if (!TryRecordResetThrottle(normalizedEmail))
        {
            logger.LogInformation("Password reset request throttled");
            return;
        }

        var settings = await settingsRepo.GetSettingsAsync();
        if (!settings.EmailEnabled)
        {
            logger.LogDebug("Password reset requested but email is disabled; ignoring");
            return;
        }

        var user = await repository.GetUserWithProfilesByEmailAsync(normalizedEmail);
        if (user is null)
        {
            return;
        }

        await repository.InvalidateOutstandingPasswordResetTicketsForUserAsync(user.Id);

        var token = GenerateResetToken();
        var ticket = new PasswordResetTicket
        {
            UserId = user.Id,
            TokenHash = HashToken(token),
            ExpiresAt = DateTime.UtcNow.AddMinutes(PasswordResetTicketLifetimeMinutes)
        };

        await repository.CreatePasswordResetTicketAsync(ticket);

        var resetLink = BuildResetLink(settings.EmailPublicBaseUrl, requestOriginFallback, token);

        try
        {
            await emailService.SendAsync(new EmailMessage
            {
                TemplateKey = EmailTemplateKey.PasswordReset,
                ToAddress = user.Email,
                ToDisplayName = user.DisplayName,
                Variables = new Dictionary<string, string>
                {
                    [EmailTemplateVariables.ServerName] = string.IsNullOrWhiteSpace(settings.ServerName) ? "Vora" : settings.ServerName,
                    [EmailTemplateVariables.UserName] = user.DisplayName,
                    [EmailTemplateVariables.ResetLink] = resetLink
                }
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to enqueue password reset email for user {UserId}", user.Id);
        }
    }

    public async Task<PasswordResetResult> ConfirmPasswordResetAsync(string token, string newPassword, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return PasswordResetResult.InvalidToken;
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
        {
            return PasswordResetResult.PasswordRejected;
        }

        var hash = HashToken(token);
        var ticket = await repository.GetActivePasswordResetTicketByHashAsync(hash);
        if (ticket is null)
        {
            return PasswordResetResult.InvalidToken;
        }

        var user = await repository.GetUserByIdAsync(ticket.UserId);
        if (user is null)
        {
            await repository.DeletePasswordResetTicketAsync(ticket);
            return PasswordResetResult.InvalidToken;
        }

        user.PasswordHash = HashPassword(newPassword);
        user.HasPassword = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await repository.UpdateUserAsync(user);

        await repository.InvalidateOutstandingPasswordResetTicketsForUserAsync(user.Id);

        return PasswordResetResult.Success;
    }

    public async Task<EmailChangeRequestResult> ChangeEmailAsync(Guid userId, Guid callingAccountId, bool callerIsAdmin, string newEmail, string requestOriginFallback, CancellationToken cancellationToken = default)
    {
        if (!callerIsAdmin && callingAccountId != userId)
        {
            throw new UnauthorizedAccessException("You may only change your own email.");
        }

        var normalized = (newEmail ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized) || !normalized.Contains('@'))
        {
            return EmailChangeRequestResult.Invalid;
        }

        var user = await repository.GetUserByIdAsync(userId)
            ?? throw new InvalidOperationException("User not found.");

        if (string.Equals(normalized, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return EmailChangeRequestResult.Unchanged;
        }

        var existing = await repository.GetUserWithProfilesByEmailAsync(normalized);
        if (existing != null && existing.Id != userId)
        {
            return EmailChangeRequestResult.AlreadyInUse;
        }

        var settings = await settingsRepo.GetSettingsAsync();

        if (callerIsAdmin || !settings.EmailEnabled)
        {
            var oldEmail = user.Email;
            user.Email = normalized;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await repository.ApplyEmailChangeAsync(user);
            if (settings.EmailEnabled)
            {
                await SendEmailChangedNoticeAsync(oldEmail, user.DisplayName, normalized, ResolveServerName(settings.ServerName), cancellationToken);
            }
            return EmailChangeRequestResult.AppliedDirectly;
        }

        await repository.InvalidateOutstandingEmailChangeTicketsForUserAsync(user.Id);

        var token = GenerateResetToken();
        var ticket = new EmailChangeTicket
        {
            UserId = user.Id,
            NewEmail = normalized,
            TokenHash = HashToken(token),
            ExpiresAt = DateTime.UtcNow.AddMinutes(EmailChangeTicketLifetimeMinutes)
        };
        await repository.CreateEmailChangeTicketAsync(ticket);

        var confirmLink = BuildEmailChangeLink(settings.EmailPublicBaseUrl, requestOriginFallback, token);

        try
        {
            await emailService.SendAsync(new EmailMessage
            {
                TemplateKey = EmailTemplateKey.EmailChange,
                ToAddress = normalized,
                ToDisplayName = user.DisplayName,
                Variables = new Dictionary<string, string>
                {
                    [EmailTemplateVariables.ServerName] = string.IsNullOrWhiteSpace(settings.ServerName) ? "Vora" : settings.ServerName,
                    [EmailTemplateVariables.UserName] = user.DisplayName,
                    [EmailTemplateVariables.NewEmail] = normalized,
                    [EmailTemplateVariables.ConfirmLink] = confirmLink
                }
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to enqueue email-change confirmation for user {UserId}", userId);
        }

        return EmailChangeRequestResult.VerificationSent;
    }

    public async Task<EmailChangeConfirmResult> ConfirmEmailChangeAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return EmailChangeConfirmResult.InvalidToken;
        }

        var hash = HashToken(token);
        var ticket = await repository.GetActiveEmailChangeTicketByHashAsync(hash);
        if (ticket is null)
        {
            return EmailChangeConfirmResult.InvalidToken;
        }

        var user = await repository.GetUserByIdAsync(ticket.UserId);
        if (user is null)
        {
            await repository.DeleteEmailChangeTicketAsync(ticket);
            return EmailChangeConfirmResult.InvalidToken;
        }

        var existing = await repository.GetUserWithProfilesByEmailAsync(ticket.NewEmail);
        if (existing != null && existing.Id != user.Id)
        {
            await repository.DeleteEmailChangeTicketAsync(ticket);
            return EmailChangeConfirmResult.AlreadyInUse;
        }

        var previousEmail = user.Email;
        user.Email = ticket.NewEmail;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await repository.ApplyEmailChangeAsync(user);

        var settings = await settingsRepo.GetSettingsAsync();
        if (settings.EmailEnabled)
        {
            await SendEmailChangedNoticeAsync(previousEmail, user.DisplayName, ticket.NewEmail, ResolveServerName(settings.ServerName), cancellationToken);
        }

        return EmailChangeConfirmResult.Success;
    }

    private static string ResolveServerName(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? "Vora" : configured;

    private async Task SendEmailChangedNoticeAsync(string oldEmail, string displayName, string newEmail, string serverName, CancellationToken cancellationToken)
    {
        try
        {
            await emailService.SendAsync(new EmailMessage
            {
                TemplateKey = EmailTemplateKey.EmailChangedNotice,
                ToAddress = oldEmail,
                ToDisplayName = displayName,
                Variables = new Dictionary<string, string>
                {
                    [EmailTemplateVariables.ServerName] = serverName,
                    [EmailTemplateVariables.UserName] = displayName,
                    [EmailTemplateVariables.NewEmail] = newEmail
                }
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to enqueue email-changed notice to the previous address.");
        }
    }

    private bool TryRecordResetThrottle(string normalizedEmail)
    {
        var key = PasswordResetThrottlePrefix + normalizedEmail;
        if (memoryCache.TryGetValue<ResetThrottleEntry>(key, out var existing) && existing is not null)
        {
            if (existing.Count >= PasswordResetRequestsPerHour) return false;
            existing.Count++;
            return true;
        }

        memoryCache.Set(
            key,
            new ResetThrottleEntry { Count = 1 },
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) }
        );
        return true;
    }

    private static string GenerateResetToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    private static string HashToken(string token)
    {
        var bytes = Encoding.UTF8.GetBytes(token);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        var base64 = Convert.ToBase64String(bytes);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string BuildResetLink(string? configuredBaseUrl, string fallbackOrigin, string token)
    {
        var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl) ? fallbackOrigin : configuredBaseUrl;
        baseUrl = baseUrl.TrimEnd('/');
        return $"{baseUrl}/reset-password?token={Uri.EscapeDataString(token)}";
    }

    private static string BuildEmailChangeLink(string? configuredBaseUrl, string fallbackOrigin, string token)
    {
        var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl) ? fallbackOrigin : configuredBaseUrl;
        baseUrl = baseUrl.TrimEnd('/');
        return $"{baseUrl}/confirm-email?token={Uri.EscapeDataString(token)}";
    }

    private sealed class ResetThrottleEntry
    {
        public int Count;
    }

    private static string GeneratePin(int length)
    {
        Span<byte> buffer = stackalloc byte[length];
        RandomNumberGenerator.Fill(buffer);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = (char)('0' + (buffer[i] % 10));
        }
        return new string(chars);
    }
    private static string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password);
    private static bool VerifyPassword(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);

    private static void EnsurePasswordMeetsPolicy(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
        {
            throw new InvalidOperationException($"Password must be at least {MinPasswordLength} characters.");
        }
    }
}
