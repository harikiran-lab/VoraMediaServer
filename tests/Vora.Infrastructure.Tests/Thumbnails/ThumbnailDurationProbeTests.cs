using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Thumbnails;
using Vora.Infrastructure.Tests.Transcoding;
using Vora.Infrastructure.Thumbnails;

namespace Vora.Infrastructure.Tests.Thumbnails;

public sealed class ThumbnailDurationProbeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-duration-probe-" + Guid.NewGuid().ToString("N"));
    private readonly FFmpegVideoThumbnailGeneratorService _generator = new(NullLogger<FFmpegVideoThumbnailGeneratorService>.Instance);

    public ThumbnailDurationProbeTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void A_missing_moov_atom_is_named_as_an_incomplete_file()
    {
        var reason = FFmpegVideoThumbnailGeneratorService.DescribeProbeFailure(
            "[mov,mp4,m4a,3gp,3g2,mj2 @ 0x1] moov atom not found\n/media/a.mp4: Invalid data found when processing input");

        reason.Should().Contain("incomplete").And.Contain("still be copying");
    }

    [Fact]
    public void A_permission_failure_is_named()
    {
        FFmpegVideoThumbnailGeneratorService.DescribeProbeFailure("/media/a.mkv: Permission denied")
            .Should().Contain("permission denied");
    }

    [Fact]
    public void An_unknown_failure_quotes_ffprobes_last_line()
    {
        FFmpegVideoThumbnailGeneratorService.DescribeProbeFailure("first\nsomething odd happened\n")
            .Should().Be("ffprobe said: something odd happened");
    }

    [Fact]
    public async Task A_half_copied_mp4_fails_with_the_reason_in_the_message()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var whole = Path.Combine(_root, "whole file.mp4");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24:duration=6",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", whole);
        var bytes = await File.ReadAllBytesAsync(whole, cancellationToken);
        var half = Path.Combine(_root, "half copied.mp4");
        await File.WriteAllBytesAsync(half, bytes[..(bytes.Length / 2)], cancellationToken);

        var generate = () => _generator.GenerateAsync(
            Parameters(half, TimeSpan.FromSeconds(6)),
            Path.Combine(_root, "out", "sprite.webp"),
            Path.Combine(_root, "out", "sprite.vtt"),
            cancellationToken);

        (await generate.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("moov atom");
    }

    [Fact]
    public async Task A_readable_file_with_spaces_in_its_path_is_probed()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var folder = Path.Combine(_root, "Tehran 1080p", "Season 3 Mp4 1080p");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Tehran S03E01.mp4");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24:duration=6",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", file);

        var duration = await _generator.ProbeDurationAsync(file, cancellationToken);

        duration.Should().NotBeNull();
        duration!.Value.TotalSeconds.Should().BeApproximately(6, 0.5);
    }

    private static VideoThumbnailGenerationParameters Parameters(string input, TimeSpan? knownDuration) => new()
    {
        InputPath = input,
        IntervalSeconds = 2,
        Width = 160,
        Height = 90,
        JpegQuality = 70,
        SpriteColumns = 5,
        KnownDuration = knownDuration
    };
}
