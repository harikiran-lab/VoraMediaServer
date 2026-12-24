using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Plugins;

public sealed class NativeWatcherRenameTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vora-rename-").FullName;
    private readonly NativeFolderWatcherProvider _watcher = new(NullLogger<NativeFolderWatcherProvider>.Instance);

    public void Dispose()
    {
        _watcher.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task A_rename_reports_the_new_name_as_added_and_then_the_old_name_as_deleted()
    {
        var calls = new List<string>();

        await _watcher.OnRenamedAsync(
            path => { calls.Add("added " + path); return Task.CompletedTask; },
            path => { calls.Add("deleted " + path); return Task.CompletedTask; },
            "/movies/Heat (1995)/Heat-trailer.mp4",
            "/movies/Heat (1995)/Heat (1995)-trailer.mp4");

        calls.Should().Equal("added /movies/Heat (1995)/Heat (1995)-trailer.mp4", "deleted /movies/Heat (1995)/Heat-trailer.mp4");
    }

    [Fact]
    public async Task A_renamed_file_on_disk_reaches_the_delete_callback_under_its_old_name()
    {
        var oldPath = Path.Combine(_dir, "Heat-trailer.mp4");
        var newPath = Path.Combine(_dir, "Heat (1995)-trailer.mp4");
        File.WriteAllText(oldPath, string.Empty);
        var deleted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var added = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        _watcher.StartWatching(Guid.NewGuid(), [_dir], 0,
            path => { if (path == newPath) added.TrySetResult(path); return Task.CompletedTask; },
            path => { deleted.TrySetResult(path); return Task.CompletedTask; });
        File.Move(oldPath, newPath);

        (await deleted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).Should().Be(oldPath);
        (await added.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).Should().Be(newPath);
    }
}
