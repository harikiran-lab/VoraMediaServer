using Vora.Application.Media;

namespace Vora.Application.Tests.Media;

public class MediaAccessGuardTests
{
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly Guid _title = Guid.NewGuid();
    private readonly Guid _extra = Guid.NewGuid();
    private static readonly MediaAccessFilter Child = new() { AllowedMovieRatings = ["G", "PG"] };

    private MediaAccessGuard Guard() => new(_media);

    [Fact]
    public async Task An_unrestricted_viewer_is_never_looked_up()
    {
        (await Guard().CanOpenAsync(_title, MediaAccessFilter.Everything)).Should().BeTrue();
        (await Guard().CanOpenExtraAsync(_extra, MediaAccessFilter.Everything)).Should().BeTrue();
        (await Guard().OpenableAsync([_title], MediaAccessFilter.Everything)).Should().Equal(_title);
        await _media.DidNotReceiveWithAnyArgs().GetAccessibleIdsAsync(default!, default!);
    }

    [Fact]
    public async Task A_restricted_viewer_opens_only_what_the_rule_lets_through()
    {
        var other = Guid.NewGuid();
        _media.GetAccessibleIdsAsync(Arg.Any<IEnumerable<Guid>>(), Child).Returns([_title]);

        (await Guard().CanOpenAsync(_title, Child)).Should().BeTrue();
        (await Guard().CanOpenAsync(other, Child)).Should().BeFalse();
        (await Guard().OpenableAsync([_title, other], Child)).Should().Equal(_title);
    }

    [Fact]
    public async Task An_extra_follows_its_title()
    {
        _media.GetExtraOwnerIdAsync(_extra).Returns(_title);
        _media.GetAccessibleIdsAsync(Arg.Any<IEnumerable<Guid>>(), Child).Returns([]);

        (await Guard().CanOpenExtraAsync(_extra, Child)).Should().BeFalse();
        (await Guard().CanOpenExtraAsync(Guid.NewGuid(), Child)).Should().BeFalse();
    }
}
