using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.IdentityModel.Tokens;
using Polly;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.RateLimiting;
using Vora.Api.Hubs;
using Vora.Api.Middleware;
using Vora.Application.Actors;
using Vora.Application.Admin;
using Vora.Application.Ai;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Auth;
using Vora.Application.Calendar;
using Vora.Application.Collections;
using Vora.Application.Devices;
using Vora.Application.Discovery;
using Vora.Application.Updates;
using Vora.Application.Watchlist;
using Vora.Application.Email;
using Vora.Application.FileSystem;
using Vora.Application.Iptv;
using Vora.Application.Libraries;
using Vora.Application.LibraryMigration;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Metadata;
using Vora.Application.Net;
using Vora.Application.Notifications;
using Vora.Application.Playlists;
using Vora.Application.Plugins;
using Vora.Application.Podcasts;
using Vora.Application.Posters;
using Vora.Application.Providers;
using Vora.Application.Recommendations;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Search;
using Vora.Application.Settings;
using Vora.Application.SmartLists;
using Vora.Application.Streaming;
using Vora.Application.Sync;
using Vora.Application.Tasks;
using Vora.Application.Templates;
using Vora.Application.Themes;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Application.Watchers;
using Vora.Application.Workers;
using Vora.Infrastructure.Analysis;
using Vora.Infrastructure.Email;
using Vora.Infrastructure.FileSystem;
using Vora.Infrastructure.Iptv;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.FanartTv;
using Vora.Plugins.Providers.Genius;
using Vora.Plugins.Providers.Itunes;
using Vora.Plugins.Providers.LastFm;
using Vora.Plugins.Providers.ListenBrainz;
using Vora.Plugins.Providers.LrcLib;
using Vora.Plugins.Providers.MusicBrainz;
using Vora.Plugins.Providers.Plex;
using Vora.Plugins.Providers.TheAudioDb;

namespace Vora.Api.Extensions;

public static class ServiceRegistrationExtensions
{
    private const string CorsPolicyName = "AllowReactApp";
    private const string AdminPolicyName = "AdminOnly";

    public static WebApplicationBuilder AddVoraServices(this WebApplicationBuilder builder)
    {
        builder.Configuration.AddVoraConfigFile();
        builder.AddVoraWindowsHosting();
        builder.AddVoraLogging();
        builder.Services.AddVoraSwagger();
        builder.Services.AddVoraOptions(builder.Configuration);
        builder.Services.AddVoraDatabase(builder.Configuration);
        builder.Services.AddVoraRepositories();
        builder.Services.AddVoraManagers();
        builder.Services.AddVoraApplicationServices();
        builder.Services.AddVoraWorkers();
        builder.Services.AddVoraInfrastructure();
        builder.Services.AddVoraEmail(builder.Configuration);
        builder.Services.AddVoraRealtime();
        builder.Services.AddVoraPluginSystem(builder.Configuration);
        builder.Services.AddVoraBackups(builder.Configuration);
        builder.Services.AddVoraAuthenticationAndAuthorization(builder.Configuration, builder.Environment);
        builder.Services.AddVoraTranscodeWorkers(builder.Configuration);
        builder.Services.AddVoraServerUpdates();
        builder.Services.AddVoraCors(builder.Configuration);
        builder.Services.AddVoraJsonOptions();
        builder.Services.AddVoraRateLimiting();
        builder.Services.AddVoraHealthChecks();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<VoraGlobalExceptionHandler>();
        builder.Services.AddVoraResponseCompression();
        return builder;
    }

    private static IHttpClientBuilder AddVoraResilience(this IHttpClientBuilder builder, int totalTimeoutSeconds)
    {
        _ = totalTimeoutSeconds;
        builder.AddStandardResilienceHandler();
        return builder;
    }

    private static IServiceCollection AddVoraResponseCompression(this IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
            {
                "application/json",
                "application/javascript",
                "text/css",
                "text/html",
                "text/json",
                "text/plain",
                "text/vtt",
                "application/vnd.apple.mpegurl",
                "image/svg+xml",
                "application/xml",
                "application/rss+xml"
            });
        });

        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

        return services;
    }

    private static IServiceCollection AddVoraHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<VoraDbContext>(name: "database", failureStatus: HealthStatus.Unhealthy);
        return services;
    }

    private static IServiceCollection AddVoraServerUpdates(this IServiceCollection services)
    {
        var version = ServerVersion.Read(typeof(WorkerHub).Assembly).Version;
        services.AddSingleton(provider => ServerInstall.Read(provider.GetRequiredService<IConfiguration>(), OperatingSystem.IsWindows()));
        services.AddSingleton(new RunningServerVersion(version));
        services.AddSingleton<ServerUpdateState>();
        services.AddSingleton<ServerUpdateChecker>();
        services.AddSingleton<ServerUpdateRunner>();
        services.AddSingleton<IServerUpdateHost>(provider => OperatingSystem.IsWindows()
            ? new Vora.Infrastructure.Updates.WindowsServerUpdateHost(provider.GetRequiredService<IConfiguration>())
            : new Vora.Infrastructure.Updates.UnavailableServerUpdateHost());
        services.AddSingleton<AutomaticServerUpdater>();
        services.AddScoped<IServerActivity, ServerActivity>();
        services.AddScoped<IServerUpdateManager, ServerUpdateManager>();
        services.AddHostedService<ServerUpdateCheckWorker>();
        services.AddHostedService<AutomaticServerUpdateWorker>();
        services.AddHttpClient(ServerUpdateChecker.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromMinutes(30);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"Vora/{version} ( https://github.com/axufuris/VoraMediaServer )");
        });
        return services;
    }

    private static IServiceCollection AddVoraRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(VoraRateLimitPolicies.AuthStrict, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientPartitionKey(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(5),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(VoraRateLimitPolicies.AuthBurst, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientPartitionKey(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(VoraRateLimitPolicies.WebhookReceive, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientPartitionKey(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 600,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(VoraRateLimitPolicies.UpdateActions, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientPartitionKey(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(VoraRateLimitPolicies.AuthPoll, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: GetClientPartitionKey(httpContext),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 90,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        return services;
    }

    private static string GetClientPartitionKey(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString();
        return string.IsNullOrEmpty(ip) ? "unknown" : ip;
    }

    private static IServiceCollection AddVoraOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<Vora.Application.Auth.JwtOptions>(configuration.GetSection(Vora.Application.Auth.JwtOptions.SectionName));
        services.Configure<Vora.Application.Settings.StoragePathsOptions>(configuration.GetSection(Vora.Application.Settings.StoragePathsOptions.SectionName));
        services.Configure<Vora.Application.Settings.ForwardedHeadersConfigOptions>(configuration.GetSection(Vora.Application.Settings.ForwardedHeadersConfigOptions.SectionName));
        services.Configure<Vora.Application.Settings.CorsConfigOptions>(configuration.GetSection(Vora.Application.Settings.CorsConfigOptions.SectionName));
        services.Configure<WorkersOptions>(configuration.GetSection(WorkersOptions.SectionName));
        return services;
    }

    private static IServiceCollection AddVoraTranscodeWorkers(this IServiceCollection services, IConfiguration configuration)
    {
        var workers = configuration.GetSection(WorkersOptions.SectionName).Get<WorkersOptions>() ?? new WorkersOptions();
        if (!workers.AcceptsWorkers)
        {
            return services;
        }

        services.AddSingleton<IWorkerRegistry>(sp => new WorkerRegistry(
            ServerVersion.Read(typeof(WorkerHub).Assembly).Version,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<WorkerRegistry>>()));
        services.AddSingleton<WorkerJoinAttempts>();
        services.AddSingleton<IWorkerJobs, WorkerJobs>();
        services.AddHostedService<TranscodeWorkerWatchdog>();
        if (workers.Dispatch)
        {
            services.AddSingleton<IWorkerChannel, SignalRWorkerChannel>();
            services.AddSingleton<TranscodeWorkerDispatch>();
        }
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, WorkerJoinTokenHandler>(WorkerJoinTokenHandler.SchemeName, null);
        services.AddAuthorization(options => options.AddPolicy(WorkerJoinTokenHandler.PolicyName, policy => policy
            .AddAuthenticationSchemes(WorkerJoinTokenHandler.SchemeName)
            .RequireAuthenticatedUser()));
        return services;
    }

    private static IServiceCollection AddVoraBackups(this IServiceCollection services, IConfiguration configuration)
    {
        var storagePaths = ReadStoragePaths(configuration);

        var backupsDir = Vora.Application.Settings.StorageRoots.Backups(storagePaths);
        Vora.Application.Settings.StorageFolderCheck.TryCreate(backupsDir);

        var dpDir = Vora.Application.Settings.StorageRoots.DataProtection(storagePaths);

        services.AddSingleton(new Vora.Application.Backups.BackupManagerOptions
        {
            DefaultDirectory = backupsDir,
            SupportedSchemaVersion = 1
        });
        services.AddSingleton(new Vora.Infrastructure.Backups.Sections.DataProtectionKeysBackupOptions
        {
            Directory = dpDir
        });

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<Vora.Application.Backups.IBackupSettingsStore, Vora.Application.Backups.BackupSettingsStore>();
        services.AddSingleton<Vora.Application.Backups.IBackupSizeEstimator, Vora.Application.Backups.BackupSizeEstimator>();
        services.AddSingleton<Vora.Application.Backups.IBackupManager, Vora.Application.Backups.BackupManager>();
        services.AddScoped<Vora.Application.Backups.IBackupTransactionFactory, Vora.Infrastructure.Backups.EfBackupTransactionFactory>();
        services.AddScoped<Vora.Infrastructure.Backups.BackupReferenceMapper>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.ServerSettingsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.AuthProvidersBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.WebhookConnectionsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.PluginSettingsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.WebhooksBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection>(sp =>
            new Vora.Infrastructure.Backups.Sections.DataProtectionKeysBackupSection(
                sp.GetRequiredService<Vora.Infrastructure.Backups.Sections.DataProtectionKeysBackupOptions>()));

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.ClientTemplateSchedulesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.EmailTemplatesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.OverlayTemplatesBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.LibraryDefinitionsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.UsersAndProfilesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.DevicesBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.CollectionsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.SmartListsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.DedupeRulesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.MediaEditsBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.IptvPlaylistsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.IptvChannelSettingsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.IptvEpgSourcesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.IptvTunerProfilesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.IptvRecordingSchedulesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.DvrRecordingsBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.DiscoveryRowsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.RequestServersBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.WatchHistoryBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.RatingsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.PlaylistsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.WatchlistsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.StationsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.AiPlaylistsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.MediaRequestsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.ExternalConnectionsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.ExternalIdentitiesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.ChannelFavoritesBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.PlaybackChoicesBackupSection>();

        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.PodcastShowsBackupSection>();
        services.AddScoped<Vora.Application.Backups.IBackupSection, Vora.Infrastructure.Backups.Sections.PodcastListeningBackupSection>();

        services.AddHostedService<BackupScheduleWorker>();
        return services;
    }

    private static WebApplicationBuilder AddVoraWindowsHosting(this WebApplicationBuilder builder)
    {
        builder.Services.AddWindowsService(options => options.ServiceName = VoraHostOptions.WindowsServiceName);
        if (VoraHostOptions.StartupTasksRunAtHostStart)
        {
            builder.Services.AddStartupTasksAtHostStart();
        }

        if (OperatingSystem.IsWindows())
        {
            AddWindowsOnlyServices(builder);
        }

        return builder;
    }

    public static IServiceCollection AddStartupTasksAtHostStart(this IServiceCollection services)
    {
        services.Insert(0, ServiceDescriptor.Singleton<IHostedService, StartupTasksAtHostStart>());
        return services;
    }

    [SupportedOSPlatform("windows")]
    private static void AddWindowsOnlyServices(WebApplicationBuilder builder)
    {
        if (WindowsServiceHelpers.IsWindowsService())
        {
            builder.Services.Configure<EventLogSettings>(settings => settings.SourceName = VoraHostOptions.WindowsServiceName);
        }

        builder.Services.AddHostedService<WindowsKeepAwakeWorker>();
    }

    private static WebApplicationBuilder AddVoraLogging(this WebApplicationBuilder builder)
    {
        var storagePaths = ReadStoragePaths(builder.Configuration);
        var logDir = Vora.Application.Settings.StorageRoots.Logs(storagePaths);
        Vora.Application.Settings.StorageFolderCheck.TryCreate(logDir);

        var bufferCapacity = builder.Configuration.GetValue<int?>("Logging:Vora:BufferCapacity") ?? 10_000;
        var retentionDays = builder.Configuration.GetValue<int?>("Logging:Vora:RetentionDays") ?? 14;

        var buffer = new Vora.Application.Logging.InMemoryLogBuffer(bufferCapacity);
        var fileSink = new Vora.Application.Logging.LogFileSink(new Vora.Application.Logging.LogFileSinkOptions
        {
            Directory = logDir,
            RetentionDays = retentionDays
        });
        var levels = new Vora.Application.Logging.LogLevelOverrideProvider();

        var defaultLevelString = builder.Configuration["Logging:LogLevel:Default"];
        if (!string.IsNullOrWhiteSpace(defaultLevelString)
            && Enum.TryParse<Microsoft.Extensions.Logging.LogLevel>(defaultLevelString, true, out var mel))
        {
            levels.DefaultLevel = mel switch
            {
                Microsoft.Extensions.Logging.LogLevel.Trace => Vora.Application.Logging.VoraLogLevel.Trace,
                Microsoft.Extensions.Logging.LogLevel.Debug => Vora.Application.Logging.VoraLogLevel.Debug,
                Microsoft.Extensions.Logging.LogLevel.Information => Vora.Application.Logging.VoraLogLevel.Information,
                Microsoft.Extensions.Logging.LogLevel.Warning => Vora.Application.Logging.VoraLogLevel.Warning,
                Microsoft.Extensions.Logging.LogLevel.Error => Vora.Application.Logging.VoraLogLevel.Error,
                Microsoft.Extensions.Logging.LogLevel.Critical => Vora.Application.Logging.VoraLogLevel.Critical,
                _ => Vora.Application.Logging.VoraLogLevel.Information
            };
        }

        // The framework emits a "Request starting"/"Request finished" pair at
        // Information for EVERY HTTP call — including the admin Logs page polling
        // itself, which otherwise floods the buffer and bloats the file. Default
        // these chatty framework categories to Warning; admins can still raise
        // them at runtime from the Logs page.
        foreach (var noisy in new[] { "Microsoft.AspNetCore", "Microsoft.Hosting.Lifetime", "System.Net.Http.HttpClient", "Microsoft.EntityFrameworkCore" })
        {
            levels.SetOverride(noisy, Vora.Application.Logging.VoraLogLevel.Warning);
        }

        builder.Services.AddSingleton<Vora.Application.Logging.ILogBuffer>(buffer);
        builder.Services.AddSingleton(fileSink);
        builder.Services.AddSingleton(levels);
        builder.Services.AddSingleton<Vora.Application.Logging.ILogManager, Vora.Application.Logging.LogManager>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Vora.Application.Logging.LogFileSink>());
        builder.Services.AddHostedService<Vora.Application.Logging.LogBroadcastHostedService>();

        builder.Logging.AddProvider(new Vora.Application.Logging.VoraLoggerProvider(buffer, fileSink, levels));
        builder.Logging.AddFilter<Vora.Application.Logging.VoraLoggerProvider>(null, Microsoft.Extensions.Logging.LogLevel.Trace);
        return builder;
    }

    private static IServiceCollection AddVoraSwagger(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.CustomOperationIds(SwaggerOperationIds.Build);
            options.SupportNonNullableReferenceTypes();
            options.UseAllOfToExtendReferenceSchemas();
        });
        return services;
    }

    internal static IServiceCollection AddVoraDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContextPool<VoraDbContext>(options =>
            options.UseNpgsql(
                VoraConnectionString.WithJitOff(configuration.GetConnectionString("DefaultConnection")),
                npgsql => npgsql.UseVector()));
        return services;
    }

    private static IServiceCollection AddVoraRepositories(this IServiceCollection services)
    {
        services.AddScoped<IActorRepository, ActorRepository>();
        services.AddScoped<IAdminNotificationRepository, AdminNotificationRepository>();
        services.AddScoped<ICalendarRepository, CalendarRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();
        services.AddScoped<ICollectionThemeRepository, CollectionThemeRepository>();
        services.AddScoped<ITitleKeywordRepository, TitleKeywordRepository>();
        services.AddScoped<IDeviceRepository, DeviceRepository>();
        services.AddScoped<IDiscoveryRepository, DiscoveryRepository>();
        services.AddScoped<IWatchlistRepository, WatchlistRepository>();
        services.AddScoped<IEmailDeliveryLogRepository, EmailDeliveryLogRepository>();
        services.AddScoped<IEmailTemplateRepository, EmailTemplateRepository>();
        services.AddScoped<IInvitationRepository, InvitationRepository>();
        services.AddScoped<IAccessTemplateRepository, AccessTemplateRepository>();
        services.AddScoped<Vora.Application.Auth.External.IAuthProviderRepository, AuthProviderRepository>();
        services.AddScoped<IChannelFavoriteRepository, ChannelFavoriteRepository>();
        services.AddScoped<IProgramReminderRepository, ProgramReminderRepository>();
        services.AddScoped<IIptvRepository, IptvRepository>();
        services.AddScoped<ILibraryRepository, LibraryRepository>();
        services.AddScoped<IMediaArtworkRepository, MediaArtworkRepository>();
        services.AddScoped<IMediaDedupeRepository, MediaDedupeRepository>();
        services.AddScoped<IMediaRepository, MediaRepository>();
        services.AddScoped<Vora.Application.Maintenance.IStorageReferenceRepository, StorageReferenceRepository>();
        services.AddScoped<Vora.Application.Maintenance.IDatabaseSizeReader, DatabaseSizeReader>();
        services.AddScoped<IMusicRepository, MusicRepository>();
        services.AddScoped<IMusicResumeRepository, MusicResumeRepository>();
        services.AddScoped<IMusicFolderRepository, MusicFolderRepository>();
        services.AddScoped<Vora.Plugins.Interfaces.IMusicBrainzIdCache, Vora.Application.Media.MusicBrainzIdCache>();
        services.AddScoped<IMusicRecommendationRepository, MusicRecommendationRepository>();
        services.AddScoped<Vora.Application.Media.Ai.IAiPlaylistRepository, AiPlaylistRepository>();
        services.AddScoped<IOpenAiRecommendationRepository, OpenAiRecommendationRepository>();
        services.AddScoped<IAiUsageRepository, AiUsageRepository>();
        services.AddScoped<IAiEndpoint, AiEndpoint>();
        services.AddScoped<IAiConnectionTester, AiConnectionTester>();
        services.AddScoped<IOpenAiClient, OpenAiClient>();
        services.AddScoped<IOverlayTemplateRepository, OverlayTemplateRepository>();
        services.AddScoped<IPlaylistRepository, PlaylistRepository>();
        services.AddScoped<IPodcastRepository, PodcastRepository>();
        services.AddScoped<IProviderConnectionRepository, ProviderConnectionRepository>();
        services.AddScoped<IRecommendationRepository, RecommendationRepository>();
        services.AddScoped<IRecommendationSnapshotRepository, RecommendationSnapshotRepository>();
        services.AddScoped<IReferenceRepository, ReferenceRepository>();
        services.AddScoped<IRequestRepository, RequestRepository>();
        services.AddScoped<ISearchRepository, SearchRepository>();
        services.AddScoped<IClientTemplateScheduleRepository, ClientTemplateScheduleRepository>();
        services.AddScoped<ISmartListRepository, SmartListRepository>();
        services.AddScoped<ISmartPlaylistRepository, SmartPlaylistRepository>();
        services.AddScoped<ISmartPlaylistEvaluator, SmartPlaylistEvaluator>();
        services.AddScoped<IStreamRepository, StreamRepository>();
        services.AddScoped<ISystemMetricRepository, SystemMetricRepository>();
        services.AddScoped<IDatabaseMemoryReader, PostgresMemoryReader>();
        services.AddScoped<ISystemSettingsRepository, SystemSettingsRepository>();
        services.AddScoped<IUserMediaStateRepository, UserMediaStateRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ILibraryMigrationRepository, LibraryMigrationRepository>();
        return services;
    }

    private static IServiceCollection AddVoraManagers(this IServiceCollection services)
    {
        services.AddScoped<IActorManager, ActorManager>();
        services.AddScoped<IAdminNotificationManager, AdminNotificationManager>();
        services.AddScoped<Vora.Application.Maintenance.IUnusedFileManager, Vora.Application.Maintenance.UnusedFileManager>();
        services.AddScoped<Vora.Application.Maintenance.IAppStorageFolderResolver, Vora.Application.Maintenance.AppStorageFolderResolver>();
        services.AddScoped<Vora.Application.Maintenance.IAppStorageMeasurer, Vora.Application.Maintenance.AppStorageMeasurer>();
        services.AddSingleton<Vora.Application.Maintenance.IAppStorageUsage, Vora.Application.Maintenance.AppStorageUsage>();
        services.AddScoped<IAiStatsManager, AiStatsManager>();
        services.AddScoped<IAuthManager, AuthManager>();
        services.AddScoped<Vora.Application.Auth.External.IAuthProviderManager, Vora.Application.Auth.External.AuthProviderManager>();
        services.AddScoped<Vora.Application.Auth.External.IExternalSignInService, Vora.Application.Auth.External.ExternalSignInService>();
        services.AddScoped<Vora.Application.Auth.External.IExternalIdentityManager, Vora.Application.Auth.External.ExternalIdentityManager>();
        services.AddSingleton<Vora.Application.Auth.External.IExternalSignInCodeStore, Vora.Application.Auth.External.ExternalSignInCodeStore>();
        services.AddSingleton<Vora.Application.Auth.Pairing.IDevicePairingStore, Vora.Application.Auth.Pairing.DevicePairingStore>();
        services.AddScoped<Vora.Application.Auth.Pairing.IDevicePairingManager, Vora.Application.Auth.Pairing.DevicePairingManager>();
        services.AddSingleton<Vora.Application.Net.ILocalAddressBook, Vora.Application.Net.LocalAddressBook>();
        services.AddScoped<Vora.Application.Net.ILanDiscoveryManager, Vora.Application.Net.LanDiscoveryManager>();
        services.AddSingleton<Vora.Application.Auth.External.Oidc.IOidcLoginStateStore, Vora.Application.Auth.External.Oidc.OidcLoginStateStore>();
        services.AddSingleton<Vora.Application.Auth.External.Oidc.IExternalPendingStore, Vora.Application.Auth.External.Oidc.ExternalPendingStore>();
        services.AddScoped<Vora.Application.Auth.External.Oidc.IOidcProviderClient, Vora.Application.Auth.External.Oidc.OidcProviderClient>();
        services.AddScoped<Vora.Application.Auth.External.Oidc.IOidcIdTokenValidator, Vora.Application.Auth.External.Oidc.OidcIdTokenValidator>();
        services.AddScoped<Vora.Application.Auth.External.Oidc.IOidcSignInManager, Vora.Application.Auth.External.Oidc.OidcSignInManager>();
        services.AddSingleton<Vora.Application.Auth.External.Ldap.ILdapDirectory, Vora.Infrastructure.Auth.NovellLdapDirectory>();
        services.AddScoped<Vora.Application.Auth.External.Ldap.ILdapSignInManager, Vora.Application.Auth.External.Ldap.LdapSignInManager>();
        services.AddScoped<IPasswordSignInService, PasswordSignInService>();
        services.AddHttpClient(Vora.Application.Auth.External.Oidc.OidcProviderClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 1_048_576;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            });
        services.AddScoped<IJwtSecurityStampValidator, JwtSecurityStampValidator>();
        services.AddScoped<IBestPathDecisionManager, BestPathDecisionManager>();
        services.AddScoped<ICalendarManager, CalendarManager>();
        services.AddScoped<ICollectionManager, CollectionManager>();
        services.AddScoped<ICollectionDescriptionService, CollectionDescriptionService>();
        services.AddScoped<ITitleKeywordService, TitleKeywordService>();
        services.AddScoped<IServerCalendar, ServerCalendar>();
        services.AddScoped<IDashboardManager, DashboardManager>();
        services.AddScoped<IDeviceManager, DeviceManager>();
        services.AddScoped<IDiscoveryManager, DiscoveryManager>();
        services.AddScoped<IWatchlistManager, WatchlistManager>();
        services.AddScoped<IDvrManager, DvrManager>();
        services.AddScoped<IEmailSettingsManager, EmailSettingsManager>();
        services.AddScoped<IEmailTemplateManager, EmailTemplateManager>();
        services.AddScoped<IInvitationManager, InvitationManager>();
        services.AddScoped<IChannelFavoritesManager, ChannelFavoritesManager>();
        services.AddScoped<IProgramReminderManager, ProgramReminderManager>();
        services.AddScoped<IIptvManager, IptvManager>();
        services.AddScoped<Vora.Application.Iptv.IIptvHealthCheckService, Vora.Application.Iptv.IptvHealthCheckService>();
        services.AddScoped<ILibraryManager, LibraryManager>();
        services.AddScoped<ILibraryMigrationManager, LibraryMigrationManager>();
        services.AddSingleton<ILibraryMigrationJobRunner, LibraryMigrationJobRunner>();
        services.AddScoped<IMediaAnalyzerManager, MediaAnalyzerManager>();
        services.AddScoped<IChangedFileCheck, ChangedFileCheck>();
        services.AddScoped<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager, Vora.Application.Analysis.OnlineMarkers.OnlineMarkerManager>();
        services.AddScoped<IMarkerAssembler, MarkerAssembler>();
        services.AddScoped<IAudioFingerprintComparer, AudioFingerprintComparer>();
        services.AddScoped<IAudioIntroDetector, AudioIntroDetector>();
        services.AddScoped<Vora.Application.Thumbnails.IVideoThumbnailManager, Vora.Application.Thumbnails.VideoThumbnailManager>();
        services.AddScoped<Vora.Application.Thumbnails.IVideoThumbnailReader, Vora.Application.Thumbnails.VideoThumbnailReader>();
        services.AddScoped<IMediaDedupeManager, MediaDedupeManager>();
        services.AddScoped<IMediaManager, MediaManager>();
        services.AddScoped<IDeletedExtrasManager, DeletedExtrasManager>();
        services.AddScoped<IMusicManager, MusicManager>();
        services.AddScoped<ILyricsManager, LyricsManager>();
        services.AddSingleton<ILocalLyricsReader, Vora.Plugins.Providers.Local.LocalLyricsReader>();
        services.AddScoped<IRecentlyPlayedManager, RecentlyPlayedManager>();
        services.AddScoped<IListeningNowManager, ListeningNowManager>();
        services.AddScoped<IMusicResumeManager, MusicResumeManager>();
        services.AddScoped<IMusicFolderManager, MusicFolderManager>();
        services.AddScoped<IContinueListeningManager, ContinueListeningManager>();
        services.AddScoped<IMusicPopularityRefresher, MusicPopularityRefresher>();
        services.AddScoped<IMusicDataSources, MusicDataSources>();
        services.AddScoped<IArtistMusicBrainzIds, ArtistMusicBrainzIds>();
        services.AddScoped<IListeningTokenSource, ListeningTokenSource>();
        services.AddSingleton<LastFmProGate>();
        services.AddTransient<IMusicBrainzArtistSearch, MusicBrainzMetadataProvider>();
        services.AddScoped<Vora.Application.Media.Ai.IMusicEmbeddingService, Vora.Application.Media.Ai.MusicEmbeddingService>();
        services.AddScoped<Vora.Application.Media.Ai.ITrackProfileService, Vora.Application.Media.Ai.TrackProfileService>();
        services.AddScoped<Vora.Application.Media.Ai.IAiPlaylistService, Vora.Application.Media.Ai.AiPlaylistService>();
        services.AddScoped<IMusicContentRatingRefresher, MusicContentRatingRefresher>();
        services.AddScoped<IMusicRecommendationManager, MusicRecommendationManager>();
        services.AddSingleton<IServerPlaybackTracker, ServerPlaybackTracker>();
        services.AddScoped<IMetadataManager, MetadataManager>();
        services.AddScoped<IMediaMatchManager, MediaMatchManager>();
        services.AddScoped<IPlaylistManager, PlaylistManager>();
        services.AddSingleton<IPlaylistImageStore, PlaylistImageStore>();
        services.AddScoped<ISmartPlaylistManager, SmartPlaylistManager>();
        services.AddScoped<IPodcastManager, PodcastManager>();
        services.AddScoped<IPluginManager, PluginManager>();
        services.AddScoped<IPluginSettingsEnvSeeder, PluginSettingsEnvSeeder>();
        services.AddScoped<IOverlayTemplateManager, OverlayTemplateManager>();
        services.AddSingleton<IOverlaySweepService, Vora.Infrastructure.Posters.OverlaySweepService>();
        services.AddScoped<IPosterOverlayManager, PosterOverlayManager>();
        services.AddScoped<IProviderConnectionManager, ProviderConnectionManager>();
        services.AddScoped<IRecommendationManager, RecommendationManager>();
        services.AddSingleton<IForYouRebuildQueue, ForYouRebuildQueue>();
        services.AddScoped<IRemoteAccessManager, RemoteAccessManager>();
        services.AddSingleton<ReachabilityProbe>();
        services.AddScoped<IRequestApprovalManager, RequestApprovalManager>();
        services.AddScoped<IRequestManager, RequestManager>();
        services.AddScoped<ISearchManager, SearchManager>();
        services.AddScoped<ILiveTvSearch, LiveTvSearch>();
        services.AddScoped<ISmartListManager, SmartListManager>();
        services.AddScoped<Vora.Application.Webhooks.IMediaWebhookManager, Vora.Application.Webhooks.MediaWebhookManager>();
        services.AddScoped<Vora.Application.Webhooks.IWebhookConnectionRepository, Vora.Infrastructure.Persistence.Repositories.WebhookConnectionRepository>();
        services.AddSingleton<Vora.Application.Webhooks.IWebhookSecretProtector, Vora.Infrastructure.Webhooks.DataProtectionWebhookSecretProtector>();
        services.AddHttpClient<Vora.Application.Webhooks.IArrRootFolderClient, Vora.Infrastructure.Webhooks.ArrRootFolderClient>();
        services.AddSingleton<Vora.Application.Webhooks.IMediaWebhookLog, Vora.Application.Webhooks.MediaWebhookLog>();
        services.AddSingleton(Vora.Application.Webhooks.MediaWebhookTimings.Default);
        services.AddSingleton<Vora.Application.Webhooks.MediaWebhookProcessor>();
        services.AddSingleton<Vora.Application.Webhooks.IMediaWebhookQueue>(sp => sp.GetRequiredService<Vora.Application.Webhooks.MediaWebhookProcessor>());
        services.AddHostedService(sp => sp.GetRequiredService<Vora.Application.Webhooks.MediaWebhookProcessor>());
        services.AddScoped<ISmartListSourceResolver, SmartListSourceResolver>();
        services.AddScoped<IStreamManager, StreamManager>();
        services.AddScoped<IMediaAccessGuard, MediaAccessGuard>();
        services.AddScoped<IPlaybackStatsManager, PlaybackStatsManager>();
        services.AddSingleton<StreamFactsCache>();
        services.AddScoped<IPlaybackChoiceManager, PlaybackChoiceManager>();
        services.AddScoped<ITrackPreferenceManager, TrackPreferenceManager>();
        services.AddScoped<ISyncAndStateManager, SyncAndStateManager>();
        services.AddScoped<ISystemSettingsManager, SystemSettingsManager>();
        services.AddScoped<IClientDefaultsManager, ClientDefaultsManager>();
        services.AddScoped<IProfileClientSettingsManager, ProfileClientSettingsManager>();
        services.AddScoped<IProfileDeviceSettingsManager, ProfileDeviceSettingsManager>();
        services.AddSingleton<ITaskQueueManager, TaskQueueManager>();
        services.AddSingleton<Vora.Plugins.Interfaces.ITaskProgressReporter, TaskProgressReporter>();
        services.AddSingleton<IThemeBundleLoader>(sp =>
            new ThemeBundleLoader(Path.Combine(AppContext.BaseDirectory, "Themes"),
                sp.GetRequiredService<ILogger<ThemeBundleLoader>>()));
        services.AddSingleton<IThemeAssetService, ThemeAssetService>();
        services.AddSingleton<IThemeRegistry, ThemeRegistry>();
        services.AddScoped<IThemeManager, ThemeManager>();
        services.AddSingleton<IClientTemplateBundleLoader>(sp =>
            new ClientTemplateBundleLoader(Path.Combine(AppContext.BaseDirectory, "Templates"),
                sp.GetRequiredService<ILogger<ClientTemplateBundleLoader>>()));
        services.AddSingleton<IClientTemplateAssetService, ClientTemplateAssetService>();
        services.AddSingleton<IClientTemplateRegistry, ClientTemplateRegistry>();
        services.AddScoped<IClientTemplateScheduleManager, ClientTemplateScheduleManager>();
        services.AddScoped<IClientTemplateManager, ClientTemplateManager>();
        services.AddScoped<IUserManager, UserManager>();
        services.AddScoped<IAccountAdminManager, AccountAdminManager>();
        services.AddScoped<IAccessTemplateManager, AccessTemplateManager>();
        services.AddScoped<IUserMediaStateManager, UserMediaStateManager>();
        return services;
    }

    private static IServiceCollection AddVoraApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<IArtworkService, ArtworkService>();
        services.AddSingleton<Vora.Application.Artwork.IRemoteImageRegistry, Vora.Application.Artwork.RemoteImageRegistry>();
        services.AddSingleton<Vora.Application.Artwork.IArtworkThumbnailService, Vora.Infrastructure.Artwork.ArtworkThumbnailService>();
        services.AddScoped<ICollectionArtworkService, CollectionArtworkService>();
        services.AddScoped<IIptvEpgService, IptvEpgService>();
        services.AddScoped<IIptvPassthroughService, IptvPassthroughService>();
        services.AddSingleton<IIptvSecretProtector, DataProtectionIptvSecretProtector>();
        services.AddSingleton<IIptvPassthroughTokenProtector, DataProtectionPassthroughTokenProtector>();
        services.AddSingleton<IIptvUpstreamResolver, IptvUpstreamResolver>();
        services.AddSingleton<ILiveSegmentRemuxer, FfmpegSegmentRemuxer>();
        services.AddSingleton<ILiveInputResolver, LiveInputResolver>();
        services.AddScoped<IIptvChannelLoader, IptvChannelLoader>();
        services.AddSingleton<IHdHomeRunClient, HdHomeRunClient>();
        services.AddScoped<IHdHomeRunStatusManager, HdHomeRunStatusManager>();
        services.AddScoped<IMediaAnalyzerService, FFmpegAnalyzerService>();
        services.AddScoped<IMediaEmbeddingService, MediaEmbeddingService>();
        services.AddScoped<IMediaIngestionService, MediaIngestionService>();
        services.AddScoped<IMetadataFetchService, MetadataFetchService>();
        services.AddScoped<IVideoFrameArtworkService, VideoFrameArtworkService>();
        services.AddScoped<Vora.Application.Media.IExtraThumbnailService, Vora.Application.Media.ExtraThumbnailService>();
        services.AddScoped<Vora.Application.Metadata.Local.ILocalMediaReader, Vora.Application.Metadata.Local.LocalMediaReader>();
        services.AddScoped<Vora.Application.Metadata.Local.ILocalMetadataChangeFinder, Vora.Application.Metadata.Local.LocalMetadataChangeFinder>();
        services.AddSingleton<Vora.Application.Artwork.ILocalArtworkLocator, Vora.Application.Artwork.LocalArtworkLocator>();
        services.AddSingleton<Vora.Application.Artwork.IVoraPosterCatalog, Vora.Application.Artwork.VoraPosterCatalog>();
        services.AddScoped<Vora.Application.Artwork.IVoraPosterAddressRefresher, Vora.Application.Artwork.VoraPosterAddressRefresher>();
        services.AddScoped<IMetadataMappingService, MetadataMappingService>();
        services.AddScoped<Vora.Application.Metadata.IRetiredRatingsProviders, Vora.Application.Metadata.RetiredRatingsProviders>();
        services.AddScoped<Vora.Application.Metadata.ISeasonRatingsRefresher, Vora.Application.Metadata.SeasonRatingsRefresher>();
        services.AddScoped<Vora.Application.Metadata.IEpisodeRangeTitles, Vora.Application.Metadata.EpisodeRangeTitles>();
        services.AddSingleton<Vora.Application.Metadata.ReferenceWriteGate>();
        services.AddScoped<IRequestNotificationService, RequestNotificationService>();
        services.AddScoped<IUserProfileImageService, UserProfileImageService>();
        services.AddScoped<Vora.Application.Subtitles.ISubtitlePreExtractionManager, Vora.Application.Subtitles.SubtitlePreExtractionManager>();
        services.AddScoped<Vora.Application.Subtitles.ISubtitleSearchManager, Vora.Application.Subtitles.SubtitleSearchManager>();
        services.AddSingleton<Vora.Application.Subtitles.IExternalSubtitleScanner, Vora.Application.Subtitles.ExternalSubtitleScanner>();
        services.AddScoped<CollectionOrderingService>();
        services.AddScoped<CollectionSyncService>();
        services.AddScoped<CollectionMembershipService>();

        services.AddSingleton<IDvrRecordingService, DvrRecordingService>();
        services.AddSingleton<IFileSystemBrowserService, FileSystemBrowserService>();
        services.AddSingleton<IFolderWatcherService, FolderWatcherService>();
        services.AddSingleton<ITimeshiftCoordinator, TimeshiftCoordinator>();
        // Every place a video encode runs, so the GPU and CPU transcode limits cover all of them.
        services.AddSingleton<Vora.Application.Streaming.IEncodeSource>(sp => sp.GetRequiredService<ITimeshiftCoordinator>());
        services.AddSingleton<Vora.Application.Streaming.IEncodeSource, PlaybackEncodes>();
        services.AddSingleton<DvrEncodes>();
        services.AddSingleton<Vora.Application.Streaming.IEncodeSource>(sp => sp.GetRequiredService<DvrEncodes>());
        services.AddSingleton<DvrConversions>();
        services.AddSingleton<IDvrConversions>(sp => sp.GetRequiredService<DvrConversions>());
        services.AddSingleton<Vora.Application.Streaming.IEncodeSlots, EncodeSlots>();
        services.AddScoped<ITimeshiftVideo, TimeshiftVideo>();
        services.AddSingleton<ITunerRegistry, TunerRegistry>();
        services.AddSingleton<ITranscodeService, FFmpegTranscodeService>();
        services.AddSingleton<ISubtitleExtractionService, FFmpegSubtitleExtractionService>();
        services.AddSingleton<IAudioTranscodeService, FFmpegAudioTranscodeService>();
        services.AddSingleton<IHardwareCapabilityService, HardwareCapabilityService>();
        services.AddSingleton<IStreamingTokenSigner, StreamingTokenSigner>();
        services.AddSingleton<Vora.Application.Thumbnails.IVideoThumbnailStorageService, Vora.Application.Thumbnails.VideoThumbnailStorageService>();
        services.AddSingleton<Vora.Application.Thumbnails.IVideoThumbnailGeneratorService, Vora.Infrastructure.Thumbnails.FFmpegVideoThumbnailGeneratorService>();
        return services;
    }

    private static IServiceCollection AddVoraWorkers(this IServiceCollection services)
    {
        services.AddHostedService<AnalyticsPollerWorker>();
        services.AddHostedService<DvrPostProcessingWorker>();
        services.AddHostedService<DvrStorageMonitorWorker>();
        services.AddHostedService<DvrWorker>();
        services.AddHostedService<EmailDispatchWorker>();
        services.AddHostedService<ForYouRebuildWorker>();
        services.AddHostedService<ProgramReminderWorker>();
        services.AddHostedService<HardwareDetectionWorker>();
        services.AddHostedService<PodcastFeedRefreshWorker>();
        services.AddHostedService<RecommendationRefreshWorker>();
        services.AddHostedService<RequestReconcileWorker>();
        services.AddHostedService<ScheduledJobWorker>();
        services.AddHostedService<StartupWatcherService>();
        services.AddSingleton<TaskJournal>();
        services.AddSingleton<Vora.Application.Tasks.ITaskJournal>(sp => sp.GetRequiredService<TaskJournal>());
        services.AddHostedService(sp => sp.GetRequiredService<TaskJournal>());
        services.AddHostedService<TaskProcessingWorker>();
        services.AddHostedService<TimeshiftJanitorWorker>();
        services.AddHostedService<LiveSessionWatchdogWorker>();
        services.AddHostedService<LanDiscoveryResponder>();
        services.AddHostedService<TranscodeJanitorWorker>();
        services.AddHostedService<TranscodeThrottleWorker>();
        return services;
    }

    private static IServiceCollection AddVoraInfrastructure(this IServiceCollection services)
    {
        services.AddHttpClient();
        // Remote-access reachability probe: a plain GET to the server's own public
        // endpoint. We only care that the connection completes, not that the TLS
        // certificate validates (a reverse proxy may present any cert), so accept
        // any server certificate for this client only.
        services.AddHttpClient(ReachabilityProbe.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            });
        services.AddHttpClient(SafeImageDownloader.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<ISafeImageDownloader, SafeImageDownloader>();
        services.AddHttpClient(Vora.Application.Devices.ClientLocationResolver.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddSingleton<Vora.Application.Devices.IClientLocationResolver, Vora.Application.Devices.ClientLocationResolver>();
        services.AddSingleton<IptvHttpClientLogger>();
        services.AddHttpClient(IptvManager.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        })
            .RemoveAllLoggers()
            .AddLogger<IptvHttpClientLogger>();
        services.AddHttpClient(PodcastManager.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Podcast Reader)");
            client.DefaultRequestHeaders.Add("Accept", "application/rss+xml, application/xml, text/xml");
        });
        // Followed by hand (every hop is address-checked), so no auto-redirect.
        services.AddHttpClient(PodcastStreamResolver.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Podcast Player)");
        })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<IPodcastStreamResolver, PodcastStreamResolver>();
        services.AddSingleton<HostRequestPacer>();
        services.AddTransient<HostPacingHandler>();
        var musicDataUserAgent = $"Vora/{ServerVersion.Read(typeof(WorkerHub).Assembly).Version} ( https://github.com/axufuris/VoraMediaServer )";
        services.AddHttpClient(MusicBrainzArtworkProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", musicDataUserAgent);
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        })
        .AddVoraResilience(totalTimeoutSeconds: 30)
        .AddHttpMessageHandler<HostPacingHandler>();
        services.AddHttpClient(ListenBrainzListeningDataProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", musicDataUserAgent);
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        })
        .AddVoraResilience(totalTimeoutSeconds: 30)
        .AddHttpMessageHandler<HostPacingHandler>();
        services.AddHttpClient(MusicBrainzMetadataProvider.WikimediaHttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", musicDataUserAgent);
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        })
        .AddVoraResilience(totalTimeoutSeconds: 30)
        .AddHttpMessageHandler<HostPacingHandler>();
        services.AddHttpClient(FanartTvMusicArtworkProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora-MusicMetadata/1.0 (https://github.com/zenith/vora)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(TheAudioDbMusicArtworkProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora-MusicMetadata/1.0 (https://github.com/zenith/vora)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(ItunesPodcastDiscoveryProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Podcast Discovery)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(Vora.Plugins.Providers.OpenSubtitles.OpenSubtitlesSubtitleProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(Vora.Plugins.Providers.TheIntroDb.TheIntroDbMarkerProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Skip Markers)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddResilienceHandler("theintrodb", pipeline => pipeline.AddTimeout(TimeSpan.FromSeconds(15)));
        services.AddHttpClient(LrcLibLyricsProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora-Lyrics/1.0 (https://github.com/zenith/vora)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 20);
        services.AddHttpClient(LastFmListeningDataProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Last.fm Scrobbler)");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(Vora.Plugins.Providers.Deezer.DeezerContentRatingProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora-MusicMetadata/1.0 (https://github.com/zenith/vora)");
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(GeniusLyricsProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora-Lyrics/1.0 (https://github.com/zenith/vora)");
        }).AddVoraResilience(totalTimeoutSeconds: 30);
        services.AddHttpClient(PlexLibrarySyncProvider.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Library Migration)");
        }).AddVoraResilience(totalTimeoutSeconds: 60);
        services.AddHttpClient(PlexLibrarySyncProvider.ProbeHttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.Add("User-Agent", "Vora/1.0 (Library Migration)");
        });
        services.AddMemoryCache();
        return services;
    }

    private static IServiceCollection AddVoraEmail(this IServiceCollection services, IConfiguration configuration)
    {
        var storagePaths = ReadStoragePaths(configuration);
        var keyPath = Vora.Application.Settings.StorageRoots.DataProtection(storagePaths);

        Vora.Application.Settings.StorageFolderCheck.TryCreate(keyPath);

        services.AddDataProtection()
            .SetApplicationName("Vora")
            .PersistKeysToFileSystem(new DirectoryInfo(keyPath));

        services.AddSingleton<IEmailSecretProtector, DataProtectionEmailSecretProtector>();
        services.AddSingleton<Vora.Application.Auth.External.IAuthSecretProtector, Vora.Infrastructure.Auth.DataProtectionAuthSecretProtector>();
        services.AddSingleton<IEmailDispatchQueue, EmailDispatchQueue>();
        services.AddScoped<IEmailTemplateRenderer, EmailTemplateRenderer>();
        services.AddScoped<IEmailTransport, SmtpEmailTransport>();
        services.AddScoped<IEmailService, EmailService>();

        return services;
    }

    private static IServiceCollection AddVoraRealtime(this IServiceCollection services)
    {
        services.AddSignalR()
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            });
        services.AddSingleton<IClientNotifier, SignalRClientNotifier>();
        return services;
    }

    private static IServiceCollection AddVoraPluginSystem(this IServiceCollection services, IConfiguration configuration)
    {
        var storagePaths = ReadStoragePaths(configuration);
        var pluginsPath = Vora.Application.Settings.StorageRoots.Plugins(storagePaths);

        using var startupLoggerFactory = LoggerFactory.Create(b => b.AddConsole());
        var startupLogger = startupLoggerFactory.CreateLogger("Vora.PluginLoader");

        services.AddVoraPlugins(pluginsPath, startupLogger);
        services.AddScoped<IPluginSettingsProvider, PluginSettingsAdapter>();
        services.AddScoped<Vora.Plugins.Interfaces.IRequestServerLookup, Vora.Application.Requests.RequestServerLookupAdapter>();
        return services;
    }

    private static StoragePathsOptions ReadStoragePaths(IConfiguration configuration)
        => configuration.GetSection(StoragePathsOptions.SectionName).Get<StoragePathsOptions>() ?? new StoragePathsOptions();

    private const string JwtSecretPlaceholder = "REPLACE_THIS_WITH_A_VERY_LONG_AND_SECURE_RANDOM_STRING_IN_PRODUCTION!";
    private const int JwtMinSecretByteLength = 32;

    private static IServiceCollection AddVoraAuthenticationAndAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var allowsDefaults = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var jwtSecret = ResolveJwtSecret(configuration, environment);

        var jwtIssuer = configuration["Jwt:Issuer"];
        if (string.IsNullOrWhiteSpace(jwtIssuer))
        {
            if (allowsDefaults)
            {
                jwtIssuer = "VoraMediaServer";
            }
            else
            {
                throw new InvalidOperationException("Jwt:Issuer is not configured. Set it via appsettings.json, environment variable (Jwt__Issuer), or user-secrets.");
            }
        }

        var jwtAudience = configuration["Jwt:Audience"];
        if (string.IsNullOrWhiteSpace(jwtAudience))
        {
            if (allowsDefaults)
            {
                jwtAudience = "VoraMediaServer";
            }
            else
            {
                throw new InvalidOperationException("Jwt:Audience is not configured. Set it via appsettings.json, environment variable (Jwt__Audience), or user-secrets.");
            }
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtIssuer,
                    ValidAudience = jwtAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"].ToString();
                        var path = context.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/Vora"))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal;
                        if (principal is null)
                        {
                            context.Fail("Principal missing.");
                            return;
                        }

                        var stampValidator = context.HttpContext.RequestServices.GetRequiredService<IJwtSecurityStampValidator>();

                        var accountIdValue = principal.GetAccountId();
                        var profileIdValue = principal.GetProfileId();
                        var accountStamp = principal.FindFirst("stamp")?.Value;
                        var profileStamp = principal.FindFirst("profileStamp")?.Value;

                        if (accountIdValue is null || string.IsNullOrEmpty(accountStamp))
                        {
                            context.Fail("Stamp missing.");
                            return;
                        }

                        var hasProfileToken = !string.IsNullOrEmpty(profileStamp);
                        var profileIdForValidation = hasProfileToken ? profileIdValue : null;

                        var isValid = await stampValidator.IsStampValidAsync(
                            accountIdValue.Value,
                            accountStamp,
                            profileIdForValidation,
                            hasProfileToken ? profileStamp : null);

                        if (!isValid)
                        {
                            context.Fail("Stamp invalid.");
                            return;
                        }

                        if (hasProfileToken && profileIdValue is Guid adminProfileId && principal.IsAdmin()
                            && !await stampValidator.HoldsServerAdminAsync(adminProfileId))
                        {
                            context.Fail("Server admin no longer held.");
                        }
                    }
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AdminPolicyName, policy => policy.RequireClaim("isAdmin", "True"));
        });

        return services;
    }

    private const string DevelopmentJwtFallbackSecret = "vora-development-only-do-not-use-in-production-environments-please";

    private static string ResolveJwtSecret(IConfiguration configuration, IHostEnvironment environment)
    {
        var jwtSecret = configuration["Jwt:SecretKey"];

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            if (string.IsNullOrWhiteSpace(jwtSecret)
                || string.Equals(jwtSecret, JwtSecretPlaceholder, StringComparison.Ordinal)
                || Encoding.UTF8.GetByteCount(jwtSecret) < JwtMinSecretByteLength)
            {
                if (environment.IsDevelopment())
                {
                    Console.WriteLine("[Vora] WARNING: Jwt:SecretKey is missing, placeholder, or too short. Using built-in development fallback. DO NOT deploy this environment to production.");
                }
                return DevelopmentJwtFallbackSecret;
            }
            return jwtSecret;
        }

        if (string.IsNullOrWhiteSpace(jwtSecret))
        {
            throw new InvalidOperationException(
                "Jwt:SecretKey is not configured. Set it via environment variable (Jwt__SecretKey) or user-secrets. The value must be at least " + JwtMinSecretByteLength + " UTF-8 bytes long.");
        }

        if (string.Equals(jwtSecret, JwtSecretPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Jwt:SecretKey is still set to the placeholder value. Replace it via environment variable (Jwt__SecretKey) or user-secrets with a unique secret of at least " + JwtMinSecretByteLength + " UTF-8 bytes.");
        }

        if (Encoding.UTF8.GetByteCount(jwtSecret) < JwtMinSecretByteLength)
        {
            throw new InvalidOperationException(
                "Jwt:SecretKey is too short. Provide a value of at least " + JwtMinSecretByteLength + " UTF-8 bytes via environment variable (Jwt__SecretKey) or user-secrets.");
        }

        return jwtSecret;
    }

    private static IServiceCollection AddVoraCors(this IServiceCollection services, IConfiguration configuration)
    {
        var configured = configuration.GetSection(Vora.Application.Settings.CorsConfigOptions.SectionName).Get<Vora.Application.Settings.CorsConfigOptions>()
            ?? new Vora.Application.Settings.CorsConfigOptions();

        var defaultOrigins = new[] { "https://localhost:5173", "http://localhost:5173" };
        var merged = defaultOrigins
            .Concat(configured.AllowedOrigins ?? new List<string>())
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        services.AddCors(options =>
        {
            options.AddPolicy(CorsPolicyName, policy =>
            {
                policy.WithOrigins(merged)
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
        });
        return services;
    }

    private static IServiceCollection AddVoraJsonOptions(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            options.SerializerOptions.Converters.Add(new Vora.Application.Serialization.UtcDateTimeConverter());
            options.SerializerOptions.Converters.Add(new Vora.Application.Serialization.NullableUtcDateTimeConverter());
            options.SerializerOptions.Converters.Add(new Vora.Application.Serialization.DateOnlyConverter());
            options.SerializerOptions.Converters.Add(new Vora.Application.Serialization.NullableDateOnlyConverter());
        });

        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            options.JsonSerializerOptions.Converters.Add(new Vora.Application.Serialization.UtcDateTimeConverter());
            options.JsonSerializerOptions.Converters.Add(new Vora.Application.Serialization.NullableUtcDateTimeConverter());
            options.JsonSerializerOptions.Converters.Add(new Vora.Application.Serialization.DateOnlyConverter());
            options.JsonSerializerOptions.Converters.Add(new Vora.Application.Serialization.NullableDateOnlyConverter());
        });

        services.AddOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>()
            .Configure<Vora.Application.Artwork.IRemoteImageRegistry>((options, remoteImages) =>
                Vora.Application.Serialization.RemoteImageJson.RememberRemoteImages(options.SerializerOptions, remoteImages));
        services.AddOptions<Microsoft.AspNetCore.Mvc.JsonOptions>()
            .Configure<Vora.Application.Artwork.IRemoteImageRegistry>((options, remoteImages) =>
                Vora.Application.Serialization.RemoteImageJson.RememberRemoteImages(options.JsonSerializerOptions, remoteImages));

        return services;
    }

    public static string CorsPolicy => CorsPolicyName;
}
