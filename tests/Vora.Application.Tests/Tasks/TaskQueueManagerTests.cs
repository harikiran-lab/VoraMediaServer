using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Tasks;

public class TaskQueueManagerTests
{
    private readonly IClientNotifier _notifier;
    private readonly TaskQueueManager _queue;

    public TaskQueueManagerTests()
    {
        _notifier = Substitute.For<IClientNotifier>();
        _queue = new TaskQueueManager(_notifier, Substitute.For<ITaskJournal>());
    }

    [Fact]
    public async Task EnqueueTask_returns_id_and_makes_task_dequeueable()
    {
        var id = _queue.EnqueueTask("test", (ct, sp) => Task.CompletedTask);

        id.Should().NotBe(Guid.Empty);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            task.Id.Should().Be(id);
            task.Name.Should().Be("test");
            task.Status.Should().Be("Pending");
            break;
        }
    }

    [Fact]
    public void A_scan_asked_for_while_the_library_is_being_ingested_is_dropped()
    {
        var libraryId = Guid.NewGuid();

        _queue.QueueLibraryAdded(libraryId, "Music");
        _queue.QueueScanLibrary(libraryId, "Music");
        _queue.QueueScanLibrary(libraryId, "Music");

        _queue.GetAllTasks().Select(t => t.Name).Should().Equal("Auto-Ingest Library: Music");
    }

    [Fact]
    public void A_forced_scan_still_queues_behind_a_running_one()
    {
        var libraryId = Guid.NewGuid();

        _queue.QueueScanLibrary(libraryId, "Movies");
        _queue.QueueScanLibrary(libraryId, "Movies", forceOverride: true);

        _queue.GetAllTasks().Should().HaveCount(2);
    }

    [Fact]
    public void Scans_of_different_libraries_both_queue()
    {
        _queue.QueueScanLibrary(Guid.NewGuid(), "Movies");
        _queue.QueueScanLibrary(Guid.NewGuid(), "Music");

        _queue.GetAllTasks().Should().HaveCount(2);
    }

    [Fact]
    public void EnqueueTask_with_same_dedupe_key_does_not_create_a_second_task()
    {
        var first = _queue.EnqueueTask("gen", (ct, sp) => Task.CompletedTask, dedupeKey: "gen-thumbs:lib1:False");
        var second = _queue.EnqueueTask("gen", (ct, sp) => Task.CompletedTask, dedupeKey: "gen-thumbs:lib1:False");

        second.Should().Be(first);
        _queue.GetAllTasks().Count(t => t.Id == first).Should().Be(1);
        _queue.GetAllTasks().Should().HaveCount(1);
    }

    [Fact]
    public void EnqueueTask_dedupe_does_not_block_a_different_dedupe_key()
    {
        var missing = _queue.EnqueueTask("gen", (ct, sp) => Task.CompletedTask, dedupeKey: "gen-thumbs:lib1:False");
        var all = _queue.EnqueueTask("gen", (ct, sp) => Task.CompletedTask, dedupeKey: "gen-thumbs:lib1:True");

        all.Should().NotBe(missing);
        _queue.GetAllTasks().Should().HaveCount(2);
    }

    [Fact]
    public void EnqueueTask_without_dedupe_key_always_enqueues()
    {
        var a = _queue.EnqueueTask("a", (ct, sp) => Task.CompletedTask);
        var b = _queue.EnqueueTask("a", (ct, sp) => Task.CompletedTask);

        b.Should().NotBe(a);
        _queue.GetAllTasks().Should().HaveCount(2);
    }

    [Fact]
    public void EnqueueTask_records_task_in_GetAllTasks_with_pending_status()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        var snapshot = _queue.GetAllTasks().ToList();

        snapshot.Should().ContainSingle(t => t.Id == id && t.Name == "alpha" && t.Status == "Pending");
    }

    [Fact]
    public void MarkTaskAsRunning_updates_status_to_Running()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        _queue.MarkTaskAsRunning(id);

        _queue.GetAllTasks().Single(t => t.Id == id).Status.Should().Be("Running");
    }

    [Fact]
    public void MarkTaskAsRunning_is_a_no_op_for_unknown_id()
    {
        var act = () => _queue.MarkTaskAsRunning(Guid.NewGuid());
        act.Should().NotThrow();
    }

    [Fact]
    public void RemoveTask_evicts_task_from_GetAllTasks()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        _queue.RemoveTask(id);

        _queue.GetAllTasks().Should().NotContain(t => t.Id == id);
    }

    [Fact]
    public void RemoveTask_is_a_no_op_for_unknown_id()
    {
        var act = () => _queue.RemoveTask(Guid.NewGuid());
        act.Should().NotThrow();
    }

    [Fact]
    public void CancelTask_returns_true_for_known_task_and_signals_cancellation()
    {
        Guid? id = null;
        id = _queue.EnqueueTask("alpha", (ct, sp) =>
        {
            ct.IsCancellationRequested.Should().BeTrue();
            return Task.CompletedTask;
        });

        var cancelled = _queue.CancelTask(id.Value);

        cancelled.Should().BeTrue();
    }

    [Fact]
    public void CancelTask_returns_false_for_unknown_id()
    {
        _queue.CancelTask(Guid.NewGuid()).Should().BeFalse();
    }

    [Fact]
    public void GetAllTasks_lists_running_tasks_before_pending_tasks()
    {
        var pending = _queue.EnqueueTask("p", (ct, sp) => Task.CompletedTask);
        var running = _queue.EnqueueTask("r", (ct, sp) => Task.CompletedTask);
        _queue.MarkTaskAsRunning(running);

        var snapshot = _queue.GetAllTasks().ToList();

        snapshot.Should().HaveCount(2);
        snapshot[0].Id.Should().Be(running);
        snapshot[1].Id.Should().Be(pending);
    }

    [Fact]
    public async Task EnqueueTask_notifies_clients_tasks_updated()
    {
        // Wire a TaskCompletionSource into the substitute so we can wait deterministically
        // instead of sleeping. EnqueueTask fires NotifyTasksUpdatedAsync on a background task.
        var notified = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _notifier.NotifyTasksUpdatedAsync().Returns(_ =>
        {
            notified.TrySetResult(true);
            return Task.CompletedTask;
        });

        _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        var completed = await Task.WhenAny(notified.Task, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        completed.Should().BeSameAs(notified.Task, "NotifyTasksUpdatedAsync should fire after EnqueueTask");
        await _notifier.Received().NotifyTasksUpdatedAsync();
    }

    [Fact]
    public async Task DequeueAsync_yields_multiple_enqueued_tasks_in_order()
    {
        var first = _queue.EnqueueTask("first", (ct, sp) => Task.CompletedTask);
        var second = _queue.EnqueueTask("second", (ct, sp) => Task.CompletedTask);
        var third = _queue.EnqueueTask("third", (ct, sp) => Task.CompletedTask);

        var seen = new List<Guid>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            seen.Add(task.Id);
            if (seen.Count == 3) break;
        }

        seen.Should().Equal(first, second, third);
    }

    [Fact]
    public void CancelTask_on_pending_task_removes_it_immediately()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        // A task that never started running has no in-flight work to wind down and
        // may be stuck behind a long-running same-key task, so cancel removes it now.
        _queue.CancelTask(id).Should().BeTrue();
        _queue.GetAllTasks().Should().NotContain(t => t.Id == id);
        // Already gone — a repeat cancel finds nothing.
        _queue.CancelTask(id).Should().BeFalse();
    }

    [Fact]
    public async Task CancelTask_keeps_a_running_task_until_RemoveTask_then_returns_false()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);
        _queue.MarkTaskAsRunning(id);

        // A running task keeps its entry (shown as "Cancelling") so its in-flight
        // work can observe cancellation; RemoveTask disposes and evicts the token.
        _queue.CancelTask(id).Should().BeTrue();
        _queue.GetAllTasks().Single(t => t.Id == id).Status.Should().Be("Cancelling");
        _queue.CancelTask(id).Should().BeTrue();

        _queue.RemoveTask(id);
        _queue.CancelTask(id).Should().BeFalse();

        await Task.CompletedTask;
    }

    [Fact]
    public void RemoveTask_disposes_associated_cancellation_token_source()
    {
        var id = _queue.EnqueueTask("alpha", (ct, sp) => Task.CompletedTask);

        var act = () => _queue.RemoveTask(id);
        act.Should().NotThrow();

        // Second remove no-ops (token already disposed and removed).
        _queue.RemoveTask(id);
    }

    [Fact]
    public async Task A_new_file_scan_does_not_wait_behind_a_libraries_analysis()
    {
        var libraryId = Guid.NewGuid();
        _queue.QueueLibraryAdded(libraryId, "Movies");
        _queue.QueueLibraryPostScan(libraryId, "Movies");
        _queue.QueueScanNewFile(libraryId, "/movies/Runner (2026)/Runner.mkv");

        var keys = new Dictionary<string, string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            keys[task.Name.Split(':')[0]] = task.ResourceKey;
            if (keys.Count == 3) break;
        }

        keys["Analyze Library"].Should().NotBe(keys["Scan File"]);
        keys["Auto-Ingest Library"].Should().Be(keys["Scan File"]);
    }

    [Fact]
    public async Task A_renamed_files_old_name_is_cleaned_up_only_after_its_new_name_is_scanned()
    {
        var libraryId = Guid.NewGuid();
        _queue.QueueScanNewFile(libraryId, "/movies/Runner (2026)/Runner.mkv");
        _queue.QueueRemoveOrphanedMedia("/movies/Runner (2026)/Runner-GROUP.mkv", libraryId);
        _queue.QueueRemoveMissingMediaUnder("/movies/Gone (2020)", libraryId);

        var keys = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            keys.Add(task.ResourceKey);
            if (keys.Count == 3) break;
        }

        keys.Distinct().Should().ContainSingle();
    }

    private sealed record FileServices(ILibraryManager Libraries, IMediaRepository Media, IMediaAnalyzerManager Analyzer, IPosterOverlayManager Overlays, IVideoThumbnailManager Thumbnails, ILibraryRepository LibraryRepository);

    private static FileServices NewFileServices() => new(
        Substitute.For<ILibraryManager>(),
        Substitute.For<IMediaRepository>(),
        Substitute.For<IMediaAnalyzerManager>(),
        Substitute.For<IPosterOverlayManager>(),
        Substitute.For<IVideoThumbnailManager>(),
        Substitute.For<ILibraryRepository>());

    private async Task RunFirstQueuedTaskAsync(FileServices services)
    {
        using var provider = new ServiceCollection()
            .AddSingleton(services.Libraries).AddSingleton(services.Media).AddSingleton(services.Analyzer)
            .AddSingleton(services.Overlays).AddSingleton(services.Thumbnails).AddSingleton(services.LibraryRepository)
            .AddSingleton<ITaskQueueManager>(_queue)
            .AddSingleton(_notifier)
            .AddSingleton<Vora.Plugins.Interfaces.ITaskProgressReporter>(new Vora.Plugins.Interfaces.NullTaskProgressReporter())
            .BuildServiceProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            await task.WorkItem(cts.Token, provider);
            break;
        }
    }

    [Fact]
    public async Task A_deleted_trailer_tells_clients_its_title_changed()
    {
        var libraryId = Guid.NewGuid();
        var movieId = Guid.NewGuid();
        const string path = "/movies/Heat (1995)/Heat (1995)-trailer.mp4";
        var services = NewFileServices();
        services.Media.MarkMediaMissingByFilePathAsync(path).Returns((Guid?)movieId);

        _queue.QueueRemoveOrphanedMedia(path, libraryId);
        await RunFirstQueuedTaskAsync(services);

        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(movieId);
    }

    [Fact]
    public async Task A_deleted_film_tells_no_title_of_a_changed_extra()
    {
        const string path = "/movies/Heat (1995)/Heat (1995).mkv";
        var services = NewFileServices();
        services.Media.MarkMediaMissingByFilePathAsync(path).Returns((Guid?)null);

        _queue.QueueRemoveOrphanedMedia(path, Guid.NewGuid());
        await RunFirstQueuedTaskAsync(services);

        await services.Media.Received(1).MarkMediaMissingByFilePathAsync(path);
        await _notifier.DidNotReceive().NotifyMediaItemUpdatedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_deleted_folder_tells_every_title_that_lost_an_extra()
    {
        var heat = Guid.NewGuid();
        var ronin = Guid.NewGuid();
        var services = NewFileServices();
        services.Media.MarkMediaMissingUnderPathAsync("/movies/Extras").Returns(new MissingUnderPath(3, [heat, ronin]));

        _queue.QueueRemoveMissingMediaUnder("/movies/Extras", Guid.NewGuid());
        await RunFirstQueuedTaskAsync(services);

        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(heat);
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(ronin);
    }

    [Fact]
    public async Task A_full_scan_removes_deleted_extras_once_it_has_checked_the_librarys_folders()
    {
        var libraryId = Guid.NewGuid();
        var libraries = Substitute.For<ILibraryManager>();
        var extras = Substitute.For<IDeletedExtrasManager>();
        var media = Substitute.For<IMediaRepository>();
        using var provider = new ServiceCollection()
            .AddSingleton(libraries).AddSingleton(extras).AddSingleton(media)
            .AddSingleton(Substitute.For<Vora.Application.Metadata.IMetadataManager>())
            .AddSingleton(Substitute.For<IMediaDedupeManager>())
            .AddSingleton(Substitute.For<IMusicManager>())
            .AddSingleton(Substitute.For<Vora.Application.Collections.ICollectionDescriptionService>())
            .AddSingleton(Substitute.For<Vora.Application.Metadata.ITitleKeywordService>())
            .AddSingleton(Substitute.For<ITaskQueueManager>())
            .AddSingleton<Vora.Plugins.Interfaces.ITaskProgressReporter>(new Vora.Plugins.Interfaces.NullTaskProgressReporter())
            .BuildServiceProvider();

        await TaskQueueManager.RunFullLibraryWorkflowAsync(provider, libraryId, "Movies", forceOverride: false, since: null, TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _ = libraries.ReportUnreachableFoldersAsync(libraryId, Arg.Any<CancellationToken>());
            _ = extras.RemoveDeletedExtrasAsync(libraryId, null, Arg.Any<CancellationToken>());
            _ = libraries.GetLibraryByIdAsync(libraryId);
        });
    }

    [Fact]
    public async Task Scanning_one_title_removes_its_deleted_extras_first()
    {
        var libraryId = Guid.NewGuid();
        var movieId = Guid.NewGuid();
        var extras = Substitute.For<IDeletedExtrasManager>();
        var mediaManager = Substitute.For<IMediaManager>();
        var services = NewFileServices();
        using var provider = new ServiceCollection()
            .AddSingleton(extras).AddSingleton(mediaManager).AddSingleton(services.Media).AddSingleton(services.Analyzer)
            .AddSingleton(services.Overlays).AddSingleton(services.Thumbnails).AddSingleton(services.LibraryRepository)
            .AddSingleton(Substitute.For<Vora.Application.Metadata.IMetadataManager>())
            .AddSingleton<ITaskQueueManager>(_queue)
            .BuildServiceProvider();

        _queue.QueueScanMediaItem(movieId, "Heat", libraryId: libraryId);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            await task.WorkItem(cts.Token, provider);
            break;
        }

        Received.InOrder(() =>
        {
            _ = extras.RemoveDeletedExtrasAsync(libraryId, movieId, Arg.Any<CancellationToken>());
            _ = mediaManager.TriggerTargetedScanAsync(movieId, Arg.Any<CancellationToken>());
        });
    }

    private Task RunScanNewFileAsync(Guid libraryId, string filePath, FileServices services)
    {
        _queue.QueueScanNewFile(libraryId, filePath);
        return RunFirstQueuedTaskAsync(services);
    }

    [Fact]
    public async Task A_file_replaced_under_a_known_path_is_analysed_again_on_its_item()
    {
        var libraryId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        const string path = "/tv/Show/Season 01/Show - S01E01.mkv";
        var services = NewFileServices();
        services.Libraries.TriggerFileScanAsync(libraryId, path, Arg.Any<CancellationToken>()).Returns(ScanFileResult.None);
        services.Media.GetItemOwningFileAsync(libraryId, path).Returns((Guid?)episodeId);
        services.Analyzer.AnalyzeChangedFileAsync(episodeId, Arg.Any<CancellationToken>()).Returns(true);

        await RunScanNewFileAsync(libraryId, path, services);

        await services.Analyzer.Received(1).AnalyzeChangedFileAsync(episodeId, Arg.Any<CancellationToken>());
        await services.Analyzer.Received(1).TriggerMediaItemSilenceDetectionAsync(episodeId, null, false, true, false, null, Arg.Any<CancellationToken>());
        await services.Overlays.Received(1).GenerateOverlaysForMediaAsync(episodeId, Arg.Any<CancellationToken>());
        _queue.GetAllTasks().Select(t => t.Name).Should().ContainSingle(n => n.StartsWith("Pre-extract Subtitles"));
    }

    [Fact]
    public async Task A_known_file_that_reads_the_same_keeps_its_badges_and_markers()
    {
        var libraryId = Guid.NewGuid();
        var movieId = Guid.NewGuid();
        const string path = "/movies/Heat (1995)/Heat.mkv";
        var services = NewFileServices();
        services.Libraries.TriggerFileScanAsync(libraryId, path, Arg.Any<CancellationToken>()).Returns(ScanFileResult.None);
        services.Media.GetItemOwningFileAsync(libraryId, path).Returns((Guid?)movieId);
        services.Analyzer.AnalyzeChangedFileAsync(movieId, Arg.Any<CancellationToken>()).Returns(false);

        await RunScanNewFileAsync(libraryId, path, services);

        await services.Overlays.DidNotReceiveWithAnyArgs().GenerateOverlaysForMediaAsync(default, TestContext.Current.CancellationToken);
        await services.Analyzer.DidNotReceiveWithAnyArgs().TriggerMediaItemSilenceDetectionAsync(default, cancellationToken: TestContext.Current.CancellationToken);
        _queue.GetAllTasks().Should().NotContain(t => t.Name.StartsWith("Pre-extract Subtitles", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Changed_video_files_are_read_again_in_one_task_with_one_thumbnail_pass()
    {
        var libraryId = Guid.NewGuid();
        var heat = Guid.NewGuid();
        var ronin = Guid.NewGuid();
        var services = NewFileServices();
        services.LibraryRepository.GetProjectedByIdAsync(libraryId, Arg.Any<System.Linq.Expressions.Expression<Func<MediaLibrary, LibraryType?>>>()).Returns(LibraryType.Movie);
        services.LibraryRepository.GetProjectedByIdAsync(libraryId, Arg.Any<System.Linq.Expressions.Expression<Func<MediaLibrary, string>>>()).Returns("Movies");
        services.Media.GetItemOwningFileAsync(libraryId, "/movies/Heat.mkv").Returns((Guid?)heat);
        services.Media.GetItemOwningFileAsync(libraryId, "/movies/Ronin.mkv").Returns((Guid?)ronin);
        services.Analyzer.AnalyzeChangedFileAsync(heat, Arg.Any<CancellationToken>()).Returns(true);
        services.Analyzer.AnalyzeChangedFileAsync(ronin, Arg.Any<CancellationToken>()).Returns(true);
        services.Thumbnails.WantsAdditionThumbnailsAsync(libraryId).Returns(true);

        _queue.QueueRereadChangedFiles(libraryId, ["/movies/Heat.mkv", "/movies/Ronin.mkv", "/movies/Heat.mkv"]);
        _queue.GetAllTasks().Select(t => t.Name).Should().Equal("Re-read 2 Changed Files");
        await RunFirstQueuedTaskAsync(services);

        await services.Overlays.Received(1).GenerateOverlaysForMediaAsync(heat, Arg.Any<CancellationToken>());
        await services.Overlays.Received(1).GenerateOverlaysForMediaAsync(ronin, Arg.Any<CancellationToken>());
        _queue.GetAllTasks().Select(t => t.Name).Count(n => n.Contains("Thumbnails", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task Changed_music_files_are_read_again_through_the_music_scanner()
    {
        var libraryId = Guid.NewGuid();
        var services = NewFileServices();
        services.LibraryRepository.GetProjectedByIdAsync(libraryId, Arg.Any<System.Linq.Expressions.Expression<Func<MediaLibrary, LibraryType?>>>()).Returns(LibraryType.Music);

        _queue.QueueRereadChangedFiles(libraryId, ["/music/Muse/Absolution/01 - Intro.flac"]);
        await RunFirstQueuedTaskAsync(services);

        await services.Libraries.Received(1).TriggerMusicFileRereadAsync(libraryId, "/music/Muse/Absolution/01 - Intro.flac", Arg.Any<CancellationToken>());
        await services.Media.DidNotReceiveWithAnyArgs().GetItemOwningFileAsync(default, "");
    }

    [Fact]
    public async Task A_file_no_item_owns_is_left_alone_when_the_scan_adds_nothing()
    {
        var libraryId = Guid.NewGuid();
        const string path = "/tv/Show/Season 01/Show - unreadable.mkv";
        var services = NewFileServices();
        services.Libraries.TriggerFileScanAsync(libraryId, path, Arg.Any<CancellationToken>()).Returns(ScanFileResult.None);
        services.Media.GetItemOwningFileAsync(libraryId, path).Returns((Guid?)null);

        await RunScanNewFileAsync(libraryId, path, services);

        await services.Analyzer.DidNotReceiveWithAnyArgs().AnalyzeChangedFileAsync(default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_scans_analysis_the_schedule_and_a_click_on_one_library_are_one_task()
    {
        var libraryId = Guid.NewGuid();

        _queue.QueueLibraryPostScan(libraryId, "Shows");
        _queue.QueueAnalyzeLibraryMediaContent(libraryId, "Shows", isScheduleTrigger: true);
        _queue.QueueAnalyzeLibraryMediaContent(libraryId, "Shows");

        _queue.GetAllTasks().Select(t => t.Name).Should().Equal("Analyze Library: Shows");
        _queue.TakeAnalysisReasons(libraryId).Should().Be(LibraryAnalysisReason.Addition | LibraryAnalysisReason.Schedule | LibraryAnalysisReason.Manual);
    }

    [Fact]
    public void A_request_while_the_analysis_runs_waits_and_runs_once_after()
    {
        var libraryId = Guid.NewGuid();
        var running = _queue.EnqueueTaskForAnalysis(libraryId);
        _queue.MarkTaskAsRunning(running);
        _queue.TakeAnalysisReasons(libraryId);

        _queue.QueueAnalyzeLibraryMediaContent(libraryId, "Movies", isScheduleTrigger: true);
        _queue.QueueAnalyzeLibraryMediaContent(libraryId, "Movies", isScheduleTrigger: true);

        _queue.GetAllTasks().Should().ContainSingle();

        _queue.RemoveTask(running);

        var followUp = _queue.GetAllTasks().Should().ContainSingle().Subject;
        followUp.Id.Should().NotBe(running);
        followUp.Status.Should().Be("Pending");
        _queue.TakeAnalysisReasons(libraryId).Should().Be(LibraryAnalysisReason.Schedule);
    }

    [Fact]
    public void Cancelling_a_running_analysis_does_not_queue_its_follow_up()
    {
        var libraryId = Guid.NewGuid();
        var running = _queue.EnqueueTaskForAnalysis(libraryId);
        _queue.MarkTaskAsRunning(running);
        _queue.QueueAnalyzeLibraryMediaContent(libraryId, "Movies");

        _queue.CancelTask(running);
        _queue.RemoveTask(running);

        _queue.GetAllTasks().Should().BeEmpty();
    }

    [Fact]
    public void A_scan_asked_for_while_the_ingest_runs_is_still_dropped_outright()
    {
        var libraryId = Guid.NewGuid();
        _queue.QueueLibraryAdded(libraryId, "Music");
        var id = _queue.GetAllTasks().Single().Id;
        _queue.MarkTaskAsRunning(id);

        _queue.QueueScanLibrary(libraryId, "Music");
        _queue.RemoveTask(id);

        _queue.GetAllTasks().Should().BeEmpty();
    }
}

internal static class AnalysisQueueTestExtensions
{
    public static Guid EnqueueTaskForAnalysis(this TaskQueueManager queue, Guid libraryId)
    {
        queue.QueueAnalyzeLibraryMediaContent(libraryId, "Movies");
        return queue.GetAllTasks().Single().Id;
    }
}
