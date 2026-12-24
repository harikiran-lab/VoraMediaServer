using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Auth;
using Vora.Application.Email;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Auth;

public class NewAccountAccessTemplateTests
{
    private const string Password = "a-long-password";
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IInvitationManager _invitations = Substitute.For<IInvitationManager>();
    private readonly IAccessTemplateManager _templates = Substitute.For<IAccessTemplateManager>();
    private readonly AuthManager _manager;
    private readonly List<User> _added = new();

    private readonly AccessTemplate _kids = new()
    {
        Name = "Kids",
        HasAllLibraryAccess = false,
        AllowedLibraryIds = [Guid.NewGuid()],
        HasAllIptvAccess = false,
        CanRequestMedia = true,
        RequestApproval = AccountRequestApproval.Conditional,
        CanTimeshiftIptv = true,
        CanUseDiscover = false
    };

    public NewAccountAccessTemplateTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RegistrationMode = RegistrationMode.Simple });
        _users.AddUserAsync(Arg.Do<User>(_added.Add)).Returns(Task.CompletedTask);
        _manager = new AuthManager(
            _users,
            _settings,
            Options.Create(new JwtOptions { Issuer = "test", Audience = "test", SecretKey = new string('x', 64) }),
            Substitute.For<IEmailService>(),
            _invitations,
            Substitute.For<IClientDefaultsManager>(),
            _templates,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AuthManager>.Instance);
    }

    private void ShouldHaveKidsAccess(User user)
    {
        user.AccessTemplateId.Should().Be(_kids.Id);
        user.HasAllLibraryAccess.Should().BeFalse();
        user.AllowedLibraryIds.Should().Equal(_kids.AllowedLibraryIds);
        user.HasAllIptvAccess.Should().BeFalse();
        user.CanRequestMedia.Should().BeTrue();
        user.RequestApproval.Should().Be(AccountRequestApproval.Conditional);
        user.CanTimeshiftIptv.Should().BeTrue();
        user.CanUseDiscover.Should().BeFalse();
        user.CanUseReleaseCalendar.Should().BeTrue();
    }

    [Fact]
    public async Task An_account_an_admin_adds_takes_the_template_they_picked()
    {
        _templates.ForNewAccountAsync(_kids.Id).Returns(_kids);

        var result = await _manager.CreateUserAsAdminAsync("sam@example.com", Password, "Sam", _kids.Id);

        result.Outcome.Should().Be(AdminCreateUserOutcome.Created);
        ShouldHaveKidsAccess(_added.Single());
    }

    [Fact]
    public async Task An_account_added_without_a_password_takes_the_template_too()
    {
        _templates.ForNewAccountAsync(_kids.Id).Returns(_kids);

        await _manager.CreatePasswordlessUserAsAdminAsync("sam@example.com", "Sam", _kids.Id);

        ShouldHaveKidsAccess(_added.Single());
    }

    [Fact]
    public async Task Someone_signing_themselves_up_takes_the_default_template()
    {
        _templates.ForNewAccountAsync(null).Returns(_kids);

        await _manager.RegisterAsync("sam@example.com", Password, "Sam", null);

        ShouldHaveKidsAccess(_added.Single());
    }

    [Fact]
    public async Task With_no_template_a_new_account_keeps_the_access_it_always_had()
    {
        await _manager.RegisterAsync("sam@example.com", Password, "Sam", null);

        var user = _added.Single();
        user.AccessTemplateId.Should().BeNull();
        user.HasAllLibraryAccess.Should().BeTrue();
        user.HasAllIptvAccess.Should().BeTrue();
        user.CanRequestMedia.Should().BeFalse();
        user.EnableAiRecommendations.Should().BeFalse();
        user.CanRecordLiveTv.Should().BeFalse();
        user.CanUseDiscover.Should().BeTrue();
        user.CanUseReleaseCalendar.Should().BeTrue();
    }

    [Fact]
    public async Task Someone_invited_takes_the_template_on_their_invitation()
    {
        var ticket = new InvitationTicket { Email = "sam@example.com", TokenHash = "hash", AccessTemplateId = _kids.Id, ExpiresAt = DateTime.UtcNow.AddDays(1) };
        _invitations.ValidateTokenAsync("token").Returns(ticket);
        _templates.ForNewAccountAsync(_kids.Id).Returns(_kids);

        await _manager.RegisterAsync("sam@example.com", Password, "Sam", null, "token");

        ShouldHaveKidsAccess(_added.Single());
        await _invitations.Received(1).ConsumeAsync("hash");
    }

    [Fact]
    public async Task An_admin_made_from_a_sign_in_provider_never_takes_a_template()
    {
        _templates.ForNewAccountAsync(Arg.Any<Guid?>()).Returns(_kids);

        var user = await _manager.CreateExternalUserAsync("boss@example.com", "Boss", isAdmin: true);

        user.AccessTemplateId.Should().BeNull();
        user.HasAllLibraryAccess.Should().BeTrue();
        await _templates.DidNotReceive().ForNewAccountAsync(Arg.Any<Guid?>());
    }

    [Fact]
    public async Task An_ordinary_account_from_a_sign_in_provider_takes_the_default_template()
    {
        _templates.ForNewAccountAsync(null).Returns(_kids);

        var user = await _manager.CreateExternalUserAsync("sam@example.com", "Sam", isAdmin: false);

        ShouldHaveKidsAccess(user);
    }
}
