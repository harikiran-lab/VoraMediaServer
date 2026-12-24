using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class LegacyDatabase : IAsyncDisposable
{
    public static readonly string[] QaHistory =
    {
        "20260927192048_StopSeedingServerSettings",
        "20260928151531_NameSeasonZeroSpecials",
        "20261001232631_AddAiPlaylistMatchCutoff",
        "20261002220851_ReplaceAiPlaylistMatchCutoffWithWindow",
        "20261002235840_AddSongProfilesAndEmbeddingSource",
        "20261003010710_RefreshArtistsForBiographies",
        "20261003013801_StoreSongProfileListsAsArrays",
    };

    public const string SetupGuideMigration = "20261004030256_AddSetupGuide";

    private const string OldChainColumns = """
        ALTER TABLE "MediaItems" ADD COLUMN "Energy" integer;
        ALTER TABLE "MediaItems" ADD COLUMN "GoodFor" text[];
        ALTER TABLE "MediaItems" ADD COLUMN "IsInstrumental" boolean;
        ALTER TABLE "MediaItems" ADD COLUMN "Moods" text[];
        ALTER TABLE "MediaItems" ADD COLUMN "ProfiledAt" timestamp with time zone;
        ALTER TABLE "MediaItems" ADD COLUMN "Themes" text[];
        ALTER TABLE "MediaItemEmbeddings" ADD COLUMN "Model" character varying(64);
        ALTER TABLE "MediaItemEmbeddings" ADD COLUMN "SourceHash" character varying(64);
        ALTER TABLE "ServerSettings" ADD COLUMN "AiPlaylistMatchWindow" double precision NOT NULL DEFAULT 0.04;
        """;

    private const string SetupGuideColumns = """
        ALTER TABLE "ServerSettings" ADD COLUMN "SetupGuideContent" integer NOT NULL DEFAULT 3;
        ALTER TABLE "ServerSettings" ADD COLUMN "SetupGuideStatus" integer NOT NULL DEFAULT 0;
        ALTER TABLE "ServerSettings" ADD COLUMN "SetupGuideStep" character varying(64);
        """;

    private readonly string _name = "vora_test_" + Guid.NewGuid().ToString("N");
    private readonly string _connectionString;

    public LegacyDatabase()
    {
        _connectionString = PostgresDatabase.IsConfigured
            ? new NpgsqlConnectionStringBuilder(PostgresDatabase.ServerConnection) { Database = _name }.ConnectionString
            : string.Empty;
    }

    public VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql(_connectionString, npgsql => npgsql.UseVector())
            .Options);

    public async Task BuildQaStateAsync(bool withSetupGuide, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.GetService<IMigrator>().MigrateAsync(MigrationHistoryTests.Initial, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(OldChainColumns, cancellationToken);

        var history = withSetupGuide ? QaHistory.Append(SetupGuideMigration) : QaHistory;
        if (withSetupGuide)
        {
            await db.Database.ExecuteSqlRawAsync(SetupGuideColumns, cancellationToken);
        }

        foreach (var id in history)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({id}, '10.0.0')",
                cancellationToken);
        }
    }

    public const string FirstCombinedMigration = "20261004151213_ChangesSinceInitial";

    public const string SecondCombinedMigration = "20261004183407_ChangesSinceInitial";

    public const string ReleasedMigration = "20261004192607_ChangesSinceInitial";

    public const string SecondReleaseMigration = "20261009020545_ChangesSinceInitial";

    public const string HardwareAccelerationMigration = "20261011233931_ChangesSinceInitial";

    public const string StreamOriginMigration = "20261012232953_ChangesSinceInitial";

    public const string LocalMetadataMigration = "20261013214138_ChangesSinceInitial";

    public const string RememberedChoicesMigration = "20261014181817_ChangesSinceInitial";

    private const string RememberedChoicesProfileColumns = """
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "PreferredAudioLanguage" character varying(16);
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "PreferredSubtitleLanguage" character varying(16);
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "SubtitleMode" integer;
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "PreferHearingImpairedSubtitles" boolean NOT NULL DEFAULT FALSE;
        """;

    private const string ColumnsSinceRememberedChoices = """
        ALTER TABLE "UserProfiles" DROP COLUMN "PreferredAudioLanguage";
        ALTER TABLE "UserProfiles" DROP COLUMN "PreferredSubtitleLanguage";
        ALTER TABLE "UserProfiles" DROP COLUMN "SubtitleMode";
        ALTER TABLE "UserProfiles" DROP COLUMN "PreferHearingImpairedSubtitles";
        """;

    public const string TrackPreferencesMigration = "20261015010727_ChangesSinceInitial";

    public const string AlbumIndexMigration = "20261015235423_ChangesSinceInitial";

    public const string VideoDimensionsMigration = "20261017000904_ChangesSinceInitial";

    private const string LibrarySortProfileColumns = """
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "LibrarySort" integer;
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "LibrarySortDescending" boolean NOT NULL DEFAULT FALSE;
        """;

    public const string LibrarySortMigration = "20261017011545_ChangesSinceInitial";

    private const string KeepHdrSettingColumns = """
        ALTER TABLE "ServerSettings" ADD COLUMN IF NOT EXISTS "PreserveHdrInTranscodes" boolean NOT NULL DEFAULT TRUE;
        """;

    private const string AutoPlayProfileColumns = """
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "AutoPlayNext" boolean NOT NULL DEFAULT TRUE;
        """;

    public const string HdrTranscodeMigration = "20261017194415_ChangesSinceInitial";

    private const string UpNextProfileColumns = """
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "UpNextOrder" integer NOT NULL DEFAULT 0;
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "EpisodeLayout" integer NOT NULL DEFAULT 0;
        """;

    public const string AutoPlayMigration = "20261017231930_ChangesSinceInitial";

    private const string ImageSubtitleDeviceColumns = """
        ALTER TABLE "ClientDevices" ADD COLUMN IF NOT EXISTS "RendersImageSubtitles" boolean;
        """;

    private const string LiveVideoChannelColumns = """
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoCodec" character varying(32);
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoProfile" character varying(32);
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoLevel" integer;
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoHeight" integer;
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoFrameRate" double precision;
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoInterlaced" boolean;
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "VideoFormatSeenAt" timestamp with time zone;
        """;

    public const string UpNextOrderMigration = "20261018072825_ChangesSinceInitial";

    public const string ImageSubtitlesMigration = "20261018192130_ChangesSinceInitial";

    public const string ThirdReleaseMigration = "20261020021843_ChangesSinceInitial";

    public const string ChannelVideoFormatMigration = "20261022014009_ChangesSinceInitial";

    private const string ThemeCollectionColumns = """
        ALTER TABLE "MediaItems" ADD COLUMN IF NOT EXISTS "Keywords" text[];
        ALTER TABLE "Collections" ADD COLUMN IF NOT EXISTS "VisibleEveryYear" boolean NOT NULL DEFAULT FALSE;
        """;

    public const string ThemeCollectionsMigration = "20261029013035_ChangesSinceInitial";

    private const string PlaySourceColumns = """
        ALTER TABLE "TrackPlayHistory" ADD COLUMN IF NOT EXISTS "Source" integer NOT NULL DEFAULT 0;
        ALTER TABLE "TrackPlayHistory" ADD COLUMN IF NOT EXISTS "SourceId" uuid;
        """;

    private const string ColumnsSinceThemeCollections = """
        ALTER TABLE "TrackPlayHistory" DROP COLUMN IF EXISTS "Source";
        ALTER TABLE "TrackPlayHistory" DROP COLUMN IF EXISTS "SourceId";
        """ + IndexesSincePlaySource;

    public const string PlaySourceMigration = "20261110034736_ChangesSinceInitial";

    public static readonly string[] HomeRowIndexes = { "IX_MediaItems_PresentByReleaseDate", "IX_MediaItems_PresentByDateAdded" };

    private const string IndexesSincePlaySource = """
        DROP INDEX IF EXISTS "IX_MediaItems_PresentByReleaseDate";
        DROP INDEX IF EXISTS "IX_MediaItems_PresentByDateAdded";
        """ + IndexesSinceHomeRowIndexes;

    public const string HomeRowIndexMigration = "20261111053514_ChangesSinceInitial";

    public static readonly string[] SearchIndexes = { "IX_MediaItems_TitleTrigram", "IX_Actors_NameTrigram", "IX_Artists_NameTrigram", "IX_Albums_TitleTrigram" };

    private const string IndexesSinceHomeRowIndexes = """
        DROP INDEX IF EXISTS "IX_MediaItems_TitleTrigram";
        DROP INDEX IF EXISTS "IX_Actors_NameTrigram";
        DROP INDEX IF EXISTS "IX_Artists_NameTrigram";
        DROP INDEX IF EXISTS "IX_Albums_TitleTrigram";
        DROP EXTENSION IF EXISTS pg_trgm;
        """ + TablesSinceSearchIndexes;

    public const string SearchIndexMigration = "20261111183206_ChangesSinceInitial";

    private const string TablesSinceSearchIndexes = """
        DROP TABLE IF EXISTS "RecommendationSnapshots";
        """ + ColumnsSinceForYouRows;

    public const string ForYouRowsMigration = "20261112020121_ChangesSinceInitial";

    private const string IptvProviderColumns = """
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "SourceType" integer NOT NULL DEFAULT 0;
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "ServerUrl" character varying(1024);
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "Username" character varying(256);
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "PasswordCiphertext" text;
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "UserAgent" character varying(512);
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "Referer" character varying(1024);
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "UseProviderGuide" boolean NOT NULL DEFAULT TRUE;
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "AccountStatus" character varying(32);
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "AccountExpiresAt" timestamp with time zone;
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "AccountMaxConnections" integer;
        ALTER TABLE "IptvPlaylists" ADD COLUMN IF NOT EXISTS "AccountCheckedAt" timestamp with time zone;
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "UserAgent" character varying(512);
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "Referer" character varying(1024);
        """;

    private const string ColumnsSinceForYouRows = """
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "SourceType";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "ServerUrl";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "Username";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "PasswordCiphertext";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "UserAgent";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "Referer";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "UseProviderGuide";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "AccountStatus";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "AccountExpiresAt";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "AccountMaxConnections";
        ALTER TABLE "IptvPlaylists" DROP COLUMN IF EXISTS "AccountCheckedAt";
        ALTER TABLE "IptvChannels" DROP COLUMN IF EXISTS "UserAgent";
        ALTER TABLE "IptvChannels" DROP COLUMN IF EXISTS "Referer";
        """ + ColumnsSinceAccessListCleanup;

    public const string IptvProvidersMigration = "20261112032459_ChangesSinceInitial";

    public const string AiRowFlagMigration = "20261113230423_ChangesSinceInitial";

    public const string AccessListCleanupMigration = "20261114051129_ChangesSinceInitial";

    public const string HiddenCollectionMigration = "20261115013813_ChangesSinceInitial";

    public const string WatchlistShowsMigration = "20261117002611_ChangesSinceInitial";

    public const string WatchlistReleaseDateMigration = "20261117005048_ChangesSinceInitial";

    public const string SignInProvidersMigration = "20261118014724_ChangesSinceInitial";

    public const string LdapProvidersMigration = "20261118035147_ChangesSinceInitial";

    private const string RowsSinceContinueListeningDefault = """
        DELETE FROM "SmartLists" WHERE "DefaultKey" = 'continue-listening';
        UPDATE "SmartLists" SET "DisplayOrder" = "DisplayOrder" - 1 WHERE "DisplayOrder" >= 1;
        """;

    private const string RowsSincePopularDefault = """
        DELETE FROM "SmartLists" WHERE "DefaultKey" = 'popular-movies-shows';
        UPDATE "SmartLists" SET "DisplayOrder" = "DisplayOrder" - 1 WHERE "DisplayOrder" >= 3;
        """;

    public const string SignInColumns = """
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "HasPassword" boolean NOT NULL DEFAULT TRUE;
        ALTER TABLE "ServerSettings" ADD COLUMN IF NOT EXISTS "PasswordSignInEnabled" boolean NOT NULL DEFAULT TRUE;
        ALTER TABLE "ServerSettings" ADD COLUMN IF NOT EXISTS "PublicBaseUrl" character varying(256);
        ALTER TABLE "AuthRefreshTokens" ADD COLUMN IF NOT EXISTS "SignInMethod" character varying(16) NOT NULL DEFAULT 'Password';
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "DisabledAt" timestamp with time zone;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "AccessTemplateId" uuid;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "RequestApproval" integer NOT NULL DEFAULT 0;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "RequestApprovalRules" text;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "AutoApproveRequests" boolean NOT NULL DEFAULT FALSE;
        ALTER TABLE "Users" ALTER COLUMN "AutoApproveRequests" SET DEFAULT FALSE;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "CanUseDiscover" boolean NOT NULL DEFAULT TRUE;
        ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "CanUseReleaseCalendar" boolean NOT NULL DEFAULT TRUE;
        """;

    private const string ColumnsSinceSignInProviders = """
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapGroupFilter";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapGroupBaseDn";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapGroupAttribute";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapUniqueIdAttribute";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapDisplayNameAttribute";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapMailAttribute";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapUserFilter";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapUserBaseDn";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapBindPasswordCiphertext";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapBindDn";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapCaCertificatePem";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapSecurity";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapPort";
        ALTER TABLE "AuthProviders" DROP COLUMN IF EXISTS "LdapHost";
        """;

    private const string ColumnsSinceWatchlistReleaseDate = """
        DROP TABLE IF EXISTS "UserExternalIdentities";
        DROP TABLE IF EXISTS "AuthProviders";
        ALTER TABLE "AuthRefreshTokens" DROP COLUMN IF EXISTS "SignInMethod";
        ALTER TABLE "ServerSettings" DROP COLUMN IF EXISTS "PublicBaseUrl";
        ALTER TABLE "ServerSettings" DROP COLUMN IF EXISTS "PasswordSignInEnabled";
        ALTER TABLE "Users" DROP COLUMN IF EXISTS "HasPassword";
        """;

    private const string ColumnsSinceWatchlistShows = """
        ALTER TABLE "UserWatchlistItems" DROP COLUMN IF EXISTS "ReleaseDate";
        """ + ColumnsSinceWatchlistReleaseDate;

    private const string CollectionHiddenColumns = """
        ALTER TABLE "Collections" ADD COLUMN IF NOT EXISTS "Hidden" boolean NOT NULL DEFAULT FALSE;
        """;

    private const string ColumnsSinceAccessListCleanup = """
        ALTER TABLE "Collections" DROP COLUMN IF EXISTS "Hidden";
        """ + ColumnsSinceWatchlistShows;

    private const string ColumnsSinceChannelVideoFormat = """
        DROP TABLE IF EXISTS "CollectionThemeVerdicts";
        DROP TABLE IF EXISTS "CollectionThemes";
        ALTER TABLE "MediaItems" DROP COLUMN IF EXISTS "Keywords";
        ALTER TABLE "Collections" DROP COLUMN IF EXISTS "VisibleEveryYear";
        """ + ColumnsSinceThemeCollections;

    private const string ColumnsSinceThirdRelease = """
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoCodec";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoProfile";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoLevel";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoHeight";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoFrameRate";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoInterlaced";
        ALTER TABLE "IptvChannels" DROP COLUMN "VideoFormatSeenAt";
        """ + ColumnsSinceChannelVideoFormat;

    private const string ColumnsSinceUpNextOrder = """
        ALTER TABLE "ClientDevices" DROP COLUMN "RendersImageSubtitles";
        """ + ColumnsSinceThirdRelease;

    private const string ColumnsSinceAutoPlay = """
        ALTER TABLE "UserProfiles" DROP COLUMN "UpNextOrder";
        ALTER TABLE "UserProfiles" DROP COLUMN "EpisodeLayout";
        """ + ColumnsSinceUpNextOrder;

    private const string ColumnsSinceHdrTranscode = """
        ALTER TABLE "UserProfiles" DROP COLUMN "AutoPlayNext";
        """ + ColumnsSinceAutoPlay;

    private const string ColumnsSinceLibrarySort = """
        ALTER TABLE "ServerSettings" DROP COLUMN "PreserveHdrInTranscodes";
        """ + ColumnsSinceHdrTranscode;

    private const string ColumnsSinceVideoDimensions = """
        ALTER TABLE "UserProfiles" DROP COLUMN "LibrarySort";
        ALTER TABLE "UserProfiles" DROP COLUMN "LibrarySortDescending";
        """ + ColumnsSinceLibrarySort;

    private const string ColumnsSinceAlbumIndex = """
        ALTER TABLE "MediaVideoTracks" DROP COLUMN "Width";
        ALTER TABLE "MediaVideoTracks" DROP COLUMN "Height";
        ALTER TABLE "MediaVideoTracks" DROP COLUMN "FrameRate";
        ALTER TABLE "StreamSessions" DROP COLUMN "OutputWidth";
        ALTER TABLE "StreamSessions" DROP COLUMN "OutputHeight";
        """ + ColumnsSinceVideoDimensions;

    private const string IndexesSinceTrackPreferences = """
        DROP INDEX "IX_Albums_ArtistId_Title";
        CREATE UNIQUE INDEX "IX_Albums_ArtistId_Title" ON "Albums" ("ArtistId", "Title");
        """ + ColumnsSinceAlbumIndex;

    private const string SinceRememberedChoices = ColumnsSinceRememberedChoices + IndexesSinceTrackPreferences;

    private const string TablesSinceLocalMetadata = """
        DROP TABLE "ProfileTitlePlaybackChoices";
        """ + SinceRememberedChoices;

    private const string ColumnsSinceStreamOrigin = """
        ALTER TABLE "MediaLibraries" DROP COLUMN "LocalMetadataMode";
        ALTER TABLE "MediaLibraries" DROP COLUMN "PreferLocalArtwork";
        """ + TablesSinceLocalMetadata;

    private const string ColumnsSinceHardwareAcceleration = """
        ALTER TABLE "StreamSessions" DROP COLUMN "IpAddress";
        ALTER TABLE "StreamSessions" DROP COLUMN "Location";
        """ + ColumnsSinceStreamOrigin;

    private const string ColumnsSinceSecondRelease = """
        ALTER TABLE "ServerSettings" DROP COLUMN "HardwareAccelerationType";
        """ + ColumnsSinceHardwareAcceleration;

    private const string ColumnsSinceRelease = """
        ALTER TABLE "MediaItems" DROP COLUMN "FullyRefreshedAt";
        """ + ColumnsSinceSecondRelease;

    private const string OldDefaultRowOrder = """
        UPDATE "SmartLists" SET "DisplayOrder" = 7 WHERE "DefaultKey" = 'recently-added-music';
        UPDATE "SmartLists" SET "DisplayOrder" = 8 WHERE "DefaultKey" = 'new-podcast-episodes';
        UPDATE "SmartLists" SET "DisplayOrder" = 9 WHERE "DefaultKey" = 'favorite-stations';
        UPDATE "SmartLists" SET "DisplayOrder" = 10 WHERE "DefaultKey" = 'recent-recordings';
        """;

    public async Task BuildEarlierCombinedStateAsync(string migrationId, bool withTaskTable, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(OldDefaultRowOrder, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceRelease, cancellationToken);
        if (!withTaskTable)
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE \"PendingTasks\"", cancellationToken);
        }

        await ReplaceCombinedMigrationAsync(db, migrationId, "10.0.8", cancellationToken);
    }

    public async Task BuildReleasedStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceRelease, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ReleasedMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildSecondReleaseStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceSecondRelease, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, SecondReleaseMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildHardwareAccelerationStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceHardwareAcceleration, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, HardwareAccelerationMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildStreamOriginStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceStreamOrigin, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, StreamOriginMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildLocalMetadataStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(TablesSinceLocalMetadata, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, LocalMetadataMigration, "10.0.9", cancellationToken);
    }

    public async Task SeedAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(RememberedChoicesProfileColumns + LibrarySortProfileColumns + KeepHdrSettingColumns + AutoPlayProfileColumns + UpNextProfileColumns + ImageSubtitleDeviceColumns + LiveVideoChannelColumns + ThemeCollectionColumns + PlaySourceColumns + IptvProviderColumns + CollectionHiddenColumns + SignInColumns + DolbyVisionProfileColumns + ChannelNumberColumns + SmartListLibraryColumns + MusicSourceColumns + ConfirmExitColumns + AutoPlayTrailersColumns, cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceRememberedChoices + ColumnsSinceVideoDimensions + ColumnsSinceDeviceNicknames + ColumnsSinceDolbyVisionProfiles + ColumnsSinceLiveTvCaptions + ColumnsSinceSmartListLibraries + ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
    }

    public async Task BuildRememberedChoicesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(SinceRememberedChoices, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, RememberedChoicesMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildTrackPreferencesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(IndexesSinceTrackPreferences, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, TrackPreferencesMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildAlbumIndexStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAlbumIndex, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AlbumIndexMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildVideoDimensionsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceVideoDimensions, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, VideoDimensionsMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildLibrarySortStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceLibrarySort, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, LibrarySortMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildAutoPlayStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAutoPlay, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AutoPlayMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildUpNextOrderStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceUpNextOrder, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, UpNextOrderMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildHdrTranscodeStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceHdrTranscode, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, HdrTranscodeMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildImageSubtitlesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceThirdRelease, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ImageSubtitlesMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildThirdReleaseStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceThirdRelease, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ThirdReleaseMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildChannelVideoFormatStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceChannelVideoFormat, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ChannelVideoFormatMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildThemeCollectionsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceThemeCollections, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ThemeCollectionsMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildPlaySourceStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(IndexesSincePlaySource, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, PlaySourceMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildHomeRowIndexStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(IndexesSinceHomeRowIndexes, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, HomeRowIndexMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildSearchIndexStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(TablesSinceSearchIndexes, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, SearchIndexMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildForYouRowsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceForYouRows, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ForYouRowsMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildIptvProvidersStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAccessListCleanup, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, IptvProvidersMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildAiRowFlagStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAccessListCleanup, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AiRowFlagMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildAccessListCleanupStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAccessListCleanup, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AccessListCleanupMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildHiddenCollectionStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceWatchlistShows, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, HiddenCollectionMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildWatchlistShowsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceWatchlistShows, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, WatchlistShowsMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildWatchlistReleaseDateStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceWatchlistReleaseDate, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, WatchlistReleaseDateMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildSignInProvidersStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceSignInProviders, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, SignInProvidersMigration, "10.0.9", cancellationToken);
    }

    public async Task BuildLdapProvidersStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(RowsSinceContinueListeningDefault, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(RowsSincePopularDefault, cancellationToken);
        await seed(db);
        await ReplaceCombinedMigrationAsync(db, LdapProvidersMigration, "10.0.9", cancellationToken);
    }

    public const string PopularRowMigration = "20261118213529_ChangesSinceInitial";

    public async Task BuildPopularRowStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"WebhookConnections\";", cancellationToken);
        await seed(db);
        await ReplaceCombinedMigrationAsync(db, PopularRowMigration, "10.0.9", cancellationToken);
    }

    public const string ContinueListeningMigration = "20261119011947_ChangesSinceInitial";

    public async Task BuildContinueListeningStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"MusicResumePoints\";", cancellationToken);
        await db.Database.ExecuteSqlRawAsync(RowsSinceContinueListeningDefault, cancellationToken);
        await seed(db);
        await ReplaceCombinedMigrationAsync(db, ContinueListeningMigration, "10.0.9", cancellationToken);
    }

    public const string LiveTvPresetMigration = "20261119235856_ChangesSinceInitial";

    public async Task BuildLiveTvPresetStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE \"ServerSettings\" DROP COLUMN \"LiveTvX264Preset\"; ALTER TABLE \"ServerSettings\" ADD COLUMN \"MaxBackgroundTranscodes\" integer NOT NULL DEFAULT 0;",
            cancellationToken);
        await ReplaceCombinedMigrationAsync(db, LiveTvPresetMigration, "10.0.9", cancellationToken);
    }

    public const string ClientDefaultsMigration = "20261123022252_ChangesSinceInitial";

    public async Task BuildClientDefaultsStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE \"ServerSettings\" DROP COLUMN \"NewProfileAutoSkipIntro\", DROP COLUMN \"NewProfileAutoSkipCredits\", DROP COLUMN \"NewProfileAutoPlayNext\", DROP COLUMN \"NewProfileUpNextOrder\", DROP COLUMN \"NewProfileEpisodeLayout\", DROP COLUMN \"NewProfileMinimumCreditsSceneSeconds\", DROP COLUMN \"NewProfileAudioLanguage\", DROP COLUMN \"NewProfileSubtitleLanguage\", DROP COLUMN \"NewProfileSubtitleMode\", DROP COLUMN \"NewProfilePreferHearingImpairedSubtitles\", DROP COLUMN \"NewProfileLibrarySort\", DROP COLUMN \"NewProfileLibrarySortDescending\";",
            cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ClientDefaultsMigration, "10.0.9", cancellationToken);
    }

    public const string DeviceDefaultsMigration = "20261124031534_ChangesSinceInitial";

    public async Task BuildDeviceDefaultsStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE \"ServerSettings\" DROP COLUMN \"DeviceDefaultBitrate\", DROP COLUMN \"DeviceDefaultMaxResolution\", DROP COLUMN \"DeviceDefaultSkipBackSeconds\", DROP COLUMN \"DeviceDefaultSkipForwardSeconds\", DROP COLUMN \"DeviceDefaultVolumeStepPercent\", DROP COLUMN \"DeviceDefaultSoundOnClick\", DROP COLUMN \"DeviceDefaultSoundOnNavOpen\", DROP COLUMN \"DeviceDefaultSoundOnMove\", DROP COLUMN \"DeviceDefaultConfirmExit\", DROP COLUMN \"DeviceDefaultAutoPlayTrailers\";",
            cancellationToken);
        await ReplaceCombinedMigrationAsync(db, DeviceDefaultsMigration, "10.0.9", cancellationToken);
    }

    public const string DeviceNicknameMigration = "20261124034118_ChangesSinceInitial";

    public async Task BuildDeviceNicknameStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"ClientDevices\" DROP COLUMN \"Nickname\";", cancellationToken);
        await ReplaceCombinedMigrationAsync(db, DeviceNicknameMigration, "10.0.9", cancellationToken);
    }

    public const string DolbyVisionProfilesMigration = "20261124072427_ChangesSinceInitial";

    private const string DolbyVisionProfileColumns = """
        ALTER TABLE "MediaVideoTracks" ADD COLUMN IF NOT EXISTS "DolbyVisionProfile" integer;
        ALTER TABLE "ClientDevices" ADD COLUMN IF NOT EXISTS "DolbyVisionProfiles" integer[];
        """;

    private const string ColumnsSinceDeviceNicknames = """
        ALTER TABLE "MediaVideoTracks" DROP COLUMN IF EXISTS "DolbyVisionProfile";
        ALTER TABLE "ClientDevices" DROP COLUMN IF EXISTS "DolbyVisionProfiles";
        """;

    public async Task BuildDolbyVisionProfilesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceDeviceNicknames + ColumnsSinceDolbyVisionProfiles + ColumnsSinceLiveTvCaptions + ColumnsSinceSmartListLibraries + ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, DolbyVisionProfilesMigration, "10.0.9", cancellationToken);
    }

    public const string ChannelNumbersMigration = "20261203011402_ChangesSinceInitial";

    private const string ChannelNumberColumns = """
        ALTER TABLE "IptvChannels" ADD COLUMN IF NOT EXISTS "ChannelNumber" character varying(16);
        """;

    private const string ColumnsSinceDolbyVisionProfiles = """
        ALTER TABLE "IptvChannels" DROP COLUMN IF EXISTS "ChannelNumber";
        """;

    public async Task BuildChannelNumbersStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceDolbyVisionProfiles + ColumnsSinceLiveTvCaptions + ColumnsSinceSmartListLibraries + ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ChannelNumbersMigration, "10.0.9", cancellationToken);
    }

    public const string LiveTvCaptionsMigration = "20261203060924_ChangesSinceInitial";

    private const string SmartListLibraryColumns = """
        ALTER TABLE "SmartLists" ADD COLUMN IF NOT EXISTS "LibraryIds" uuid[] NOT NULL DEFAULT ARRAY[]::uuid[];
        """;

    private const string ColumnsSinceLiveTvCaptions = """
        ALTER TABLE "SmartLists" ADD COLUMN IF NOT EXISTS "LibraryId" uuid;
        UPDATE "SmartLists" SET "LibraryId" = "LibraryIds"[1] WHERE cardinality("LibraryIds") > 0;
        ALTER TABLE "SmartLists" DROP COLUMN IF EXISTS "LibraryIds";
        CREATE INDEX IF NOT EXISTS "IX_SmartLists_LibraryId" ON "SmartLists" ("LibraryId");
        DO $$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_SmartLists_MediaLibraries_LibraryId') THEN
                ALTER TABLE "SmartLists" ADD CONSTRAINT "FK_SmartLists_MediaLibraries_LibraryId" FOREIGN KEY ("LibraryId") REFERENCES "MediaLibraries" ("Id") ON DELETE CASCADE;
            END IF;
        END $$;
        """;

    public async Task BuildLiveTvCaptionsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceLiveTvCaptions + ColumnsSinceSmartListLibraries + ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, LiveTvCaptionsMigration, "10.0.9", cancellationToken);
    }

    public const string SmartListLibrariesMigration = "20261209064850_ChangesSinceInitial";

    private const string MusicSourceColumns = """
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "ListenBrainzToken" character varying(128);
        ALTER TABLE "UserProfiles" ADD COLUMN IF NOT EXISTS "ListenBrainzUsername" character varying(128);
        ALTER TABLE "MediaItems" ADD COLUMN IF NOT EXISTS "MusicBrainzRecordingId" character varying(36);
        ALTER TABLE "MediaItems" ADD COLUMN IF NOT EXISTS "PopularitySource" character varying(16);
        ALTER TABLE "ArtistSimilarities" ADD COLUMN IF NOT EXISTS "SimilarArtistMusicBrainzId" character varying(36);
        ALTER TABLE "Artists" ADD COLUMN IF NOT EXISTS "PopularitySource" character varying(16);
        ALTER TABLE "Artists" ADD COLUMN IF NOT EXISTS "BiographySource" character varying(16);
        ALTER TABLE "Albums" ADD COLUMN IF NOT EXISTS "PopularitySource" character varying(16);
        """;

    private const string ColumnsSinceSmartListLibraries = """
        ALTER TABLE "UserProfiles" DROP COLUMN IF EXISTS "ListenBrainzToken";
        ALTER TABLE "UserProfiles" DROP COLUMN IF EXISTS "ListenBrainzUsername";
        ALTER TABLE "MediaItems" DROP COLUMN IF EXISTS "MusicBrainzRecordingId";
        ALTER TABLE "MediaItems" DROP COLUMN IF EXISTS "PopularitySource";
        ALTER TABLE "ArtistSimilarities" DROP COLUMN IF EXISTS "SimilarArtistMusicBrainzId";
        ALTER TABLE "Artists" DROP COLUMN IF EXISTS "PopularitySource";
        ALTER TABLE "Artists" DROP COLUMN IF EXISTS "BiographySource";
        ALTER TABLE "Albums" DROP COLUMN IF EXISTS "PopularitySource";
        """;

    public async Task BuildSmartListLibrariesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceSmartListLibraries + ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, SmartListLibrariesMigration, "10.0.9", cancellationToken);
    }

    public const string MusicSourcesMigration = "20261212012312_ChangesSinceInitial";

    private const string ConfirmExitColumns = """
        ALTER TABLE "ServerSettings" ADD COLUMN IF NOT EXISTS "DeviceDefaultConfirmExit" boolean NOT NULL DEFAULT TRUE;
        """;

    private const string ColumnsSinceMusicSources = """
        ALTER TABLE "ServerSettings" DROP COLUMN IF EXISTS "DeviceDefaultConfirmExit";
        """;

    public async Task BuildMusicSourcesStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceMusicSources + ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, MusicSourcesMigration, "10.0.9", cancellationToken);
    }

    public const string ConfirmExitMigration = "20261212170738_ChangesSinceInitial";

    private const string AutoPlayTrailersColumns = """
        ALTER TABLE "ServerSettings" ADD COLUMN IF NOT EXISTS "DeviceDefaultAutoPlayTrailers" boolean NOT NULL DEFAULT TRUE;
        """;

    private const string ColumnsSinceConfirmExit = """
        ALTER TABLE "ServerSettings" DROP COLUMN IF EXISTS "DeviceDefaultAutoPlayTrailers";
        """;

    public async Task BuildConfirmExitStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceConfirmExit + ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ConfirmExitMigration, "10.0.9", cancellationToken);
    }

    public const string AutoPlayTrailersMigration = "20261212235137_ChangesSinceInitial";

    private const string ColumnsSinceAutoPlayTrailers = """
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'ServerSettings' AND column_name = 'DeviceDefaultSkipBackSeconds') THEN
                ALTER TABLE "ServerSettings" RENAME COLUMN "DeviceDefaultSkipBackSeconds" TO "DeviceDefaultSeekStepSeconds";
            END IF;
        END $$;
        ALTER TABLE "ServerSettings" DROP COLUMN IF EXISTS "DeviceDefaultSkipForwardSeconds";
        """;

    public async Task BuildAutoPlayTrailersStateAsync(int seekStepSeconds, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAutoPlayTrailers + ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE \"ServerSettings\" SET \"DeviceDefaultSeekStepSeconds\" = {seekStepSeconds}", cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AutoPlayTrailersMigration, "10.0.9", cancellationToken);
    }

    public const string SkipStepsMigration = "20261214180000_ChangesSinceInitial";

    private const string ColumnsSinceSkipSteps = """
        ALTER TABLE IF EXISTS "MusicResumePoints" DROP COLUMN IF EXISTS "PositionSeconds";
        ALTER TABLE IF EXISTS "MusicResumePoints" DROP COLUMN IF EXISTS "SourceName";
        ALTER TABLE IF EXISTS "PodcastEpisodeProfileStates" DROP COLUMN IF EXISTS "HiddenFromContinueListening";
        """;

    public async Task BuildSkipStepsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceSkipSteps + ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, SkipStepsMigration, "10.0.9", cancellationToken);
    }

    public const string ResumePlacesMigration = "20261215020132_ChangesSinceInitial";

    private const string ColumnsSinceResumePlaces = """
        ALTER TABLE IF EXISTS "MediaLibraries" DROP COLUMN IF EXISTS "MarkerSource";
        ALTER TABLE IF EXISTS "MediaLibraries" DROP COLUMN IF EXISTS "FindMarkersOnPlayback";
        ALTER TABLE IF EXISTS "MediaItems" DROP COLUMN IF EXISTS "OnlineMarkersCheckedAt";
        ALTER TABLE IF EXISTS "MediaItemMarkers" DROP COLUMN IF EXISTS "Origin";
        ALTER TABLE IF EXISTS "MediaItemMarkers" DROP COLUMN IF EXISTS "SharedAt";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "OnlineMarkersSyncTime";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "OnlineMarkersRefreshDays";
        """;

    public async Task BuildResumePlacesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceResumePlaces + ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ResumePlacesMigration, "10.0.9", cancellationToken);
    }

    public const string OnlineMarkersMigration = "20261215054547_ChangesSinceInitial";

    private const string ColumnsSinceOnlineMarkers = """
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "DeviceDefaultContinueWatchingTiles";
        """;

    public async Task BuildOnlineMarkersStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceOnlineMarkers + ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, OnlineMarkersMigration, "10.0.9", cancellationToken);
    }

    public const string ContinueWatchingTilesMigration = "20261215173743_ChangesSinceInitial";

    private const string ColumnsSinceContinueWatchingTiles = """
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "ServerId";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "LanDiscoveryEnabled";
        """;

    public async Task BuildContinueWatchingTilesStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceContinueWatchingTiles + ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ContinueWatchingTilesMigration, "10.0.9", cancellationToken);
    }

    public const string ServerIdMigration = "20261216010115_ChangesSinceInitial";

    private const string ColumnsSinceServerId = """
        ALTER TABLE IF EXISTS "MediaVideoTracks" DROP COLUMN IF EXISTS "CodecTag";
        """;

    public async Task BuildServerIdStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceServerId + ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ServerIdMigration, "10.0.9", cancellationToken);
    }

    public const string CodecTagMigration = "20261216014856_ChangesSinceInitial";

    private const string ColumnsSinceCodecTag = """
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "AutomaticUpdatesEnabled";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "AutomaticUpdateWindowStart";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "AutomaticUpdateWindowEnd";
        """;

    public async Task BuildCodecTagStateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceCodecTag + ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, CodecTagMigration, "10.0.9", cancellationToken);
    }

    public const string AutomaticUpdatesMigration = "20261216232705_ChangesSinceInitial";

    private const string ColumnsSinceAutomaticUpdates = """
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "DisabledAt";
        """;

    public async Task BuildAutomaticUpdatesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAutomaticUpdates + ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AutomaticUpdatesMigration, "10.0.9", cancellationToken);
    }

    public const string TurnedOffAccountsMigration = "20261218031016_ChangesSinceInitial";

    private const string ColumnsSinceTurnedOffAccounts = """
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "AccessTemplateId";
        ALTER TABLE IF EXISTS "InvitationTickets" DROP COLUMN IF EXISTS "AccessTemplateId";
        DROP TABLE IF EXISTS "AccessTemplates";
        """;

    public async Task BuildTurnedOffAccountsStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceTurnedOffAccounts + ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, TurnedOffAccountsMigration, "10.0.9", cancellationToken);
    }

    public const string AccessTemplatesMigration = "20261218035252_ChangesSinceInitial";

    private const string ColumnsSinceAccessTemplates = """
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "ConvertDolbyVisionProfile7";
        """ + TablesSinceProfileSeven;

    public async Task BuildAccessTemplatesStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceAccessTemplates, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, AccessTemplatesMigration, "10.0.9", cancellationToken);
    }

    public const string ProfileSevenMigration = "20261218152020_ChangesSinceInitial";

    private const string TablesSinceProfileSeven = """
        DROP TABLE IF EXISTS "ProgramReminders";
        """;

    public async Task BuildProfileSevenStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(TablesSinceProfileSeven, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ProfileSevenMigration, "10.0.9", cancellationToken);
    }

    public const string ProgramRemindersMigration = "20261219014451_ChangesSinceInitial";

    private const string ColumnsSinceProgramReminders = """
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "DeviceDefaultTitleLogos";
        """ + ColumnsSinceTitleLogos;

    public async Task BuildProgramRemindersStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceProgramReminders, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, ProgramRemindersMigration, "10.0.9", cancellationToken);
    }

    public const string TitleLogosMigration = "20261220015610_ChangesSinceInitial";

    private const string ColumnsSinceTitleLogos = """
        ALTER TABLE IF EXISTS "Users" ADD COLUMN IF NOT EXISTS "AutoApproveRequests" boolean NOT NULL DEFAULT FALSE;
        ALTER TABLE IF EXISTS "AccessTemplates" ADD COLUMN IF NOT EXISTS "AutoApproveRequests" boolean NOT NULL DEFAULT FALSE;
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "RequestApproval";
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "RequestApprovalRules";
        ALTER TABLE IF EXISTS "AccessTemplates" DROP COLUMN IF EXISTS "RequestApproval";
        ALTER TABLE IF EXISTS "MediaRequests" DROP COLUMN IF EXISTS "AutoApproved";
        ALTER TABLE IF EXISTS "MediaRequests" DROP COLUMN IF EXISTS "ApprovalReasons";
        ALTER TABLE IF EXISTS "MediaRequests" DROP COLUMN IF EXISTS "ApprovalNotes";
        ALTER TABLE IF EXISTS "MediaRequests" DROP COLUMN IF EXISTS "MissingEpisodes";
        ALTER TABLE IF EXISTS "MediaRequests" DROP COLUMN IF EXISTS "MissingSeasons";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "RequestApprovalMode";
        ALTER TABLE IF EXISTS "ServerSettings" DROP COLUMN IF EXISTS "RequestApprovalRules";
        """ + ColumnsSinceRequestApproval;

    public async Task BuildTitleLogosStateAsync(Func<VoraDbContext, Task> seed, Func<VoraDbContext, Task> afterRevert, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceTitleLogos, cancellationToken);
        await afterRevert(db);
        await ReplaceCombinedMigrationAsync(db, TitleLogosMigration, "10.0.9", cancellationToken);
    }

    public const string RequestApprovalMigration = "20261220035233_ChangesSinceInitial";

    private const string ColumnsSinceRequestApproval = """
        ALTER TABLE IF EXISTS "AuthRefreshTokens" DROP COLUMN IF EXISTS "ReplacedById";
        """ + ColumnsSinceRefreshReplacement;

    public async Task BuildRequestApprovalStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceRequestApproval, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, RequestApprovalMigration, "10.0.9", cancellationToken);
    }

    public const string RefreshReplacementMigration = "20261221035610_ChangesSinceInitial";

    private const string ColumnsSinceRefreshReplacement = """
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "CanUseDiscover";
        ALTER TABLE IF EXISTS "Users" DROP COLUMN IF EXISTS "CanUseReleaseCalendar";
        ALTER TABLE IF EXISTS "AccessTemplates" DROP COLUMN IF EXISTS "CanUseDiscover";
        ALTER TABLE IF EXISTS "AccessTemplates" DROP COLUMN IF EXISTS "CanUseReleaseCalendar";
        """;

    public async Task BuildRefreshReplacementStateAsync(Func<VoraDbContext, Task> seed, CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        await seed(db);
        await db.Database.ExecuteSqlRawAsync(ColumnsSinceRefreshReplacement, cancellationToken);
        await ReplaceCombinedMigrationAsync(db, RefreshReplacementMigration, "10.0.9", cancellationToken);
    }

    private static async Task ReplaceCombinedMigrationAsync(VoraDbContext db, string migrationId, string productVersion, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = {MigrationHistoryTests.ChangesSinceInitial}",
            cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({migrationId}, {productVersion})",
            cancellationToken);
    }

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (!PostgresDatabase.IsConfigured) return;

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(PostgresDatabase.ServerConnection) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
