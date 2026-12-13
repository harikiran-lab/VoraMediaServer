using Vora.Infrastructure.FileSystem;

namespace Vora.Infrastructure.Tests;

public sealed class FolderWatcherCopyWaitTests : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-copy-wait-" + Guid.NewGuid().ToString("N"));

    public FolderWatcherCopyWaitTests()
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
    public async Task A_finished_file_is_ready_after_one_check()
    {
        var file = Path.Combine(_root, "done.mp4");
        await File.WriteAllBytesAsync(file, new byte[1024], TestContext.Current.CancellationToken);

        var ready = await FolderWatcherService.WaitUntilCopiedAsync(file, Interval, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        ready.Should().BeTrue();
    }

    [Fact]
    public async Task A_growing_file_is_waited_for_until_it_stops_growing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var file = Path.Combine(_root, "copying.mp4");
        await File.WriteAllBytesAsync(file, new byte[16], cancellationToken);

        var copy = Task.Run(async () =>
        {
            for (var i = 0; i < 6; i++)
            {
                await Task.Delay(Interval / 2, cancellationToken);
                await using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                await stream.WriteAsync(new byte[1024], cancellationToken);
            }
        }, cancellationToken);

        var ready = await FolderWatcherService.WaitUntilCopiedAsync(file, Interval, TimeSpan.FromSeconds(30), cancellationToken);
        await copy;

        ready.Should().BeTrue();
        new FileInfo(file).Length.Should().Be(16 + 6 * 1024);
    }

    [Fact]
    public async Task A_file_removed_while_waiting_is_not_ready()
    {
        var file = Path.Combine(_root, "gone.mp4");
        await File.WriteAllBytesAsync(file, new byte[16], TestContext.Current.CancellationToken);
        File.Delete(file);

        var ready = await FolderWatcherService.WaitUntilCopiedAsync(file, Interval, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        ready.Should().BeFalse();
    }

    [Fact]
    public async Task An_empty_file_is_not_taken_as_finished_until_the_limit()
    {
        var file = Path.Combine(_root, "empty.mp4");
        await File.WriteAllBytesAsync(file, [], TestContext.Current.CancellationToken);

        var started = DateTime.UtcNow;
        var ready = await FolderWatcherService.WaitUntilCopiedAsync(file, Interval, Interval * 3, TestContext.Current.CancellationToken);

        ready.Should().BeTrue();
        (DateTime.UtcNow - started).Should().BeGreaterThanOrEqualTo(Interval * 3 - TimeSpan.FromMilliseconds(50));
    }
}
