using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Posters.Dtos;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Posters.Providers;

public class LocalImageSharpOverlayProvider(ILogger<LocalImageSharpOverlayProvider> logger) : IOverlayProvider
{
    private const string CustomArtworkUrlPrefix = "/api/artwork/custom/";
    private const string CompositeRatingsType = "composite_ratings";
    private const float BackgroundOpacity = 0.65f;
    private const float BezierCircleKappa = 0.5522847498f;
    private static readonly byte BackgroundAlphaByte = (byte)(BackgroundOpacity * 255f);
    private const float CompositeGapPct = 0.04f;
    private const float CompositeFontHeightPct = 0.35f;
    private const float CompositeFontWidthPct = 0.45f;
    private const float CompositeLogoHeightPct = 0.40f;
    private const float CompositeLogoTopPct = 0.10f;
    private const float CompositeTextYPct = 0.75f;
    private const int CompositeMaxItems = 3;
    private const int MaxCanvasWidthPx = 1280;
    private const int OverlayJpegQuality = 90;
    private const double PosterAspect = 2.0 / 3.0;
    private const double StillAspect = 16.0 / 9.0;

    private static readonly JsonSerializerOptions ConfigurationParseOptions = new() { PropertyNameCaseInsensitive = true };

    public string Id => "local_imagesharp_overlays";
    public string Name => "Vora Native Overlays";
    public string Version => "1.0.0";
    public string Description => "Natively generates poster overlays using SixLabors.ImageSharp.";
    public bool IsSystemPlugin => true;
    public string Type => "OverlayEngine";

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>
    {
        new() { Key = "enable_schedule", Label = "Enable Nightly Generation", Type = "boolean", DefaultValue = "false" },
        new() { Key = "schedule_time", Label = "Schedule Time", Type = "time", DefaultValue = "03:00" }
    };

    public async Task<string> GenerateOverlayAsync(OverlayMediaDto item, string originalArtworkPath, string templateJson, string outputDirectory, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(originalArtworkPath))
        {
            return originalArtworkPath;
        }

        var layoutElements = JsonSerializer.Deserialize<List<OverlayElementDto>>(templateJson, ConfigurationParseOptions);
        if (layoutElements == null || layoutElements.Count == 0)
        {
            return originalArtworkPath;
        }

        var cacheKey = ComputeOverlayCacheKey(item, originalArtworkPath, templateJson);
        var outputFileName = $"{item.Id}_overlay_{cacheKey}.jpg";
        var outputPath = System.IO.Path.Combine(outputDirectory, outputFileName);

        if (File.Exists(outputPath))
        {
            return $"{CustomArtworkUrlPrefix}{outputFileName}";
        }

        using var baseImage = await Image.LoadAsync<Rgba32>(originalArtworkPath, cancellationToken);

        var targetAspect = string.Equals(item.MediaType, "Episode", StringComparison.OrdinalIgnoreCase) ? StillAspect : PosterAspect;
        NormalizeToTargetAspect(baseImage, targetAspect);

        if (baseImage.Width > MaxCanvasWidthPx)
        {
            var scale = (double)MaxCanvasWidthPx / baseImage.Width;
            var newHeight = (int)Math.Round(baseImage.Height * scale);
            baseImage.Mutate(x => x.Resize(new ResizeOptions
            {
                Size = new Size(MaxCanvasWidthPx, newHeight),
                Mode = ResizeMode.Stretch,
                Sampler = KnownResamplers.Lanczos3
            }));
        }

        var basePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Overlays");

        foreach (var element in layoutElements)
        {
            if (string.IsNullOrWhiteSpace(element.Type))
            {
                continue;
            }

            if (element.Type == CompositeRatingsType)
            {
                await DrawCompositeRatingsAsync(baseImage, item, element, basePath, cancellationToken);
                continue;
            }

            await DrawBadgeElementAsync(baseImage, item, element, basePath, cancellationToken);
        }

        var encoder = new JpegEncoder { Quality = OverlayJpegQuality };

        await baseImage.SaveAsJpegAsync(outputPath, encoder, cancellationToken);
        return $"{CustomArtworkUrlPrefix}{outputFileName}";
    }

    // Clients render posters at 2:3 and episode stills at 16:9, both with badges
    // placed as percentages of the base image. Center-crop the base to the aspect
    // the client will show (2:3 for posters, 16:9 for episode stills) so the baked
    // overlay matches exactly — otherwise a 16:9 still forced to 2:3 gets its sides
    // chopped off and then pillarboxes in the still container.
    private static void NormalizeToTargetAspect(Image<Rgba32> image, double targetAspect)
    {
        var currentAspect = (double)image.Width / image.Height;
        if (Math.Abs(currentAspect - targetAspect) < 0.001)
        {
            return;
        }

        int cropWidth, cropHeight;
        if (currentAspect > targetAspect)
        {
            cropHeight = image.Height;
            cropWidth = (int)Math.Round(image.Height * targetAspect);
        }
        else
        {
            cropWidth = image.Width;
            cropHeight = (int)Math.Round(image.Width / targetAspect);
        }

        var cropX = Math.Max(0, (image.Width - cropWidth) / 2);
        var cropY = Math.Max(0, (image.Height - cropHeight) / 2);
        image.Mutate(x => x.Crop(new Rectangle(cropX, cropY, cropWidth, cropHeight)));
    }

    private const string CacheKeyVersion = "v13-seasons-draw-the-librarys-rating-sources";

    // Derived from CacheKeyVersion's leading "vN" so a single bump (which authors
    // already do when the compositing output changes) both busts the cached files
    // and forces every already-overlaid item to re-generate once via the regen gate.
    public int LayoutVersion => int.TryParse(
        new string(CacheKeyVersion.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray()),
        out var v) ? v : 1;

    private static string ComputeOverlayCacheKey(OverlayMediaDto item, string originalArtworkPath, string templateJson)
    {
        var sourceInfo = new FileInfo(originalArtworkPath);

        var builder = new StringBuilder();
        builder.Append(CacheKeyVersion).Append('|');
        builder.Append(templateJson).Append('|');
        builder.Append(sourceInfo.Length.ToString(CultureInfo.InvariantCulture)).Append('|');
        builder.Append(sourceInfo.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)).Append('|');
        builder.Append(item.Resolution).Append('|');
        builder.Append(item.VideoFormat).Append('|');
        builder.Append(item.AudioCodec).Append('|');
        builder.Append(item.ContentRating).Append('|');
        builder.Append(item.HasStinger).Append('|');
        builder.Append(item.Edition).Append('|');
        builder.Append(item.ServerAdminRating?.ToString(CultureInfo.InvariantCulture)).Append('|');
        builder.Append(item.ThirdPartyRating1Name).Append('|');
        builder.Append(item.ThirdPartyRating1?.ToString(CultureInfo.InvariantCulture)).Append('|');
        builder.Append(item.ThirdPartyRating2Name).Append('|');
        builder.Append(item.ThirdPartyRating2?.ToString(CultureInfo.InvariantCulture));

        // Only a title that draws the tag adds to the key, so every other poster keeps
        // the file name it already has.
        if (item.HasMultipleAudio)
        {
            builder.Append("|multi-audio");
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    private async Task DrawBadgeElementAsync(Image<Rgba32> baseImage, OverlayMediaDto item, OverlayElementDto element, string basePath, CancellationToken cancellationToken = default)
    {
        var badgePath = BadgeResolver.DetermineBadgePath(item, element.Type, basePath);
        if (string.IsNullOrEmpty(badgePath) || !File.Exists(badgePath))
        {
            return;
        }

        using var badgeImage = await Image.LoadAsync<Rgba32>(badgePath, cancellationToken);

        var targetWidth = Math.Max(1, (int)(baseImage.Width * element.WidthPct));
        var targetHeight = Math.Max(1, (int)(baseImage.Height * element.HeightPct));
        var targetX = (int)(baseImage.Width * element.XPct);
        var targetY = (int)(baseImage.Height * element.YPct);

        var paddingX = (int)Math.Max(3, targetWidth * 0.1f);
        var paddingY = (int)Math.Max(3, targetHeight * 0.1f);
        var radius = Math.Min(paddingX, paddingY) * 0.8f;
        var maxBadgeW = Math.Max(1, targetWidth - (paddingX * 2));
        var maxBadgeH = Math.Max(1, targetHeight - (paddingY * 2));

        badgeImage.Mutate(x => x.Resize(new ResizeOptions
        {
            Size = new Size(maxBadgeW, maxBadgeH),
            Mode = ResizeMode.Max,
            Sampler = KnownResamplers.Lanczos3
        }));

        var finalX = targetX + paddingX + ((maxBadgeW - badgeImage.Width) / 2);
        var finalY = targetY + paddingY + ((maxBadgeH - badgeImage.Height) / 2);

        baseImage.Mutate(x =>
        {
            DrawRoundedBackground(x, targetX, targetY, targetWidth, targetHeight, radius);
            x.DrawImage(badgeImage, new Point(finalX, finalY), 1f);
        });
    }

    private static void DrawRoundedBackground(IImageProcessingContext context, float x, float y, float w, float h, float r)
    {
        if (w <= 0f || h <= 0f)
        {
            return;
        }

        if (r * 2f > w) r = w / 2f;
        if (r * 2f > h) r = h / 2f;

        var fill = Brushes.Solid(Color.FromPixel(new Rgba32(0, 0, 0, BackgroundAlphaByte)));

        if (r <= 0f)
        {
            var rectangle = new PathBuilder().AddRectangle(x, y, w, h).Build();
            context.Paint(canvas => canvas.Fill(fill, rectangle));
            return;
        }

        var k1 = r * (1f - BezierCircleKappa);

        var topLineStart = new PointF(x + r, y);
        var topLineEnd = new PointF(x + w - r, y);
        var rightLineStart = new PointF(x + w, y + r);
        var rightLineEnd = new PointF(x + w, y + h - r);
        var bottomLineStart = new PointF(x + w - r, y + h);
        var bottomLineEnd = new PointF(x + r, y + h);
        var leftLineStart = new PointF(x, y + h - r);
        var leftLineEnd = new PointF(x, y + r);

        var path = new PathBuilder()
            .AddLine(topLineStart, topLineEnd)
            .AddCubicBezier(topLineEnd, new PointF(x + w - k1, y), new PointF(x + w, y + k1), rightLineStart)
            .AddLine(rightLineStart, rightLineEnd)
            .AddCubicBezier(rightLineEnd, new PointF(x + w, y + h - k1), new PointF(x + w - k1, y + h), bottomLineStart)
            .AddLine(bottomLineStart, bottomLineEnd)
            .AddCubicBezier(bottomLineEnd, new PointF(x + k1, y + h), new PointF(x, y + h - k1), leftLineStart)
            .AddLine(leftLineStart, leftLineEnd)
            .AddCubicBezier(leftLineEnd, new PointF(x, y + k1), new PointF(x + k1, y), topLineStart)
            .CloseFigure()
            .Build();

        context.Paint(canvas => canvas.Fill(fill, path));
    }

    private async Task DrawCompositeRatingsAsync(Image<Rgba32> baseImage, OverlayMediaDto item, OverlayElementDto element, string basePath, CancellationToken cancellationToken = default)
    {
        var ratings = ResolveRatingSlots(item, basePath);
        if (ratings.Count == 0)
        {
            return;
        }

        var containerWidth = Math.Max(1, (int)(baseImage.Width * element.WidthPct));
        var containerHeight = Math.Max(1, (int)(baseImage.Height * element.HeightPct));
        var targetX = (int)(baseImage.Width * element.XPct);
        var targetY = (int)(baseImage.Height * element.YPct);

        var gap = (int)Math.Max(2, containerHeight * CompositeGapPct);
        var boxHeight = (containerHeight - (gap * (CompositeMaxItems - 1))) / CompositeMaxItems;
        var radius = containerWidth * 0.1f;

        var padding = (int)Math.Max(4, containerWidth * 0.1f);
        var innerWidth = Math.Max(1, containerWidth - (padding * 2));

        var font = TryLoadCompositeFont(boxHeight, innerWidth);

        foreach (var (slot, rating) in ratings)
        {
            await DrawCompositeRatingRowAsync(baseImage, rating, targetX, targetY, containerWidth, boxHeight, gap, radius, innerWidth, slot, font, cancellationToken);
        }
    }

    private static List<(int Slot, (string ImagePath, decimal Score) Rating)> ResolveRatingSlots(OverlayMediaDto item, string basePath)
    {
        var sources = new[]
        {
            (Path: BadgeResolver.GetPlatformLogoPath("Vora", item.ServerAdminRating, basePath), Score: item.ServerAdminRating),
            (Path: BadgeResolver.GetPlatformLogoPath(item.ThirdPartyRating1Name, item.ThirdPartyRating1, basePath), Score: item.ThirdPartyRating1),
            (Path: BadgeResolver.GetPlatformLogoPath(item.ThirdPartyRating2Name, item.ThirdPartyRating2, basePath), Score: item.ThirdPartyRating2),
        };

        var ratings = new List<(int Slot, (string ImagePath, decimal Score) Rating)>();
        for (var slot = 0; slot < sources.Length; slot++)
        {
            var (path, score) = sources[slot];
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && score is decimal value)
            {
                ratings.Add((slot, (path, value)));
            }
        }

        return ratings;
    }

    private Font? TryLoadCompositeFont(int boxHeight, int innerWidth)
    {
        try
        {
            var maxFontByHeight = boxHeight * CompositeFontHeightPct;
            var maxFontByWidth = innerWidth * CompositeFontWidthPct;
            var fontSize = Math.Max(10f, Math.Min(maxFontByHeight, maxFontByWidth));

            if (SystemFonts.TryGet("Arial", out var fontFamily))
            {
                return fontFamily.CreateFont(fontSize, FontStyle.Bold);
            }

            if (SystemFonts.Families.Any())
            {
                return SystemFonts.Families.First().CreateFont(fontSize, FontStyle.Bold);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load font for composite ratings overlay.");
        }

        return null;
    }

    private async Task DrawCompositeRatingRowAsync(
        Image<Rgba32> baseImage,
        (string ImagePath, decimal Score) rating,
        int targetX,
        int targetY,
        int containerWidth,
        int boxHeight,
        int gap,
        float radius,
        int innerWidth,
        int index,
        Font? font,
        CancellationToken cancellationToken = default)
    {
        var currentBoxY = targetY + (index * (boxHeight + gap));

        baseImage.Mutate(x => DrawRoundedBackground(x, targetX, currentBoxY, containerWidth, boxHeight, radius));

        using var logoImage = await Image.LoadAsync<Rgba32>(rating.ImagePath, cancellationToken);

        var maxLogoW = Math.Max(1, innerWidth);
        var maxLogoH = Math.Max(1, (int)(boxHeight * CompositeLogoHeightPct));

        logoImage.Mutate(x => x.Resize(new ResizeOptions
        {
            Size = new Size(maxLogoW, maxLogoH),
            Mode = ResizeMode.Max,
            Sampler = KnownResamplers.Lanczos3
        }));

        var logoX = targetX + ((containerWidth - logoImage.Width) / 2);
        var logoY = currentBoxY + (int)(boxHeight * CompositeLogoTopPct);

        baseImage.Mutate(x => x.DrawImage(logoImage, new Point(logoX, logoY), 1f));

        if (font == null)
        {
            return;
        }

        string scoreText;
        if (BadgeResolver.IsRottenTomatoesLogo(rating.ImagePath))
        {
            scoreText = $"{Math.Round(rating.Score)}%";
        }
        else if (BadgeResolver.IsVoraRatingLogo(rating.ImagePath))
        {
            scoreText = rating.Score.ToString("0");
        }
        else
        {
            scoreText = rating.Score.ToString("0.0");
        }

        var textOptions = new RichTextOptions(font)
        {
            Origin = new PointF(targetX + (containerWidth / 2f), currentBoxY + (boxHeight * CompositeTextYPct)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        baseImage.Mutate(x => x.Paint(canvas => canvas.DrawText(textOptions, scoreText, Brushes.Solid(Color.White), null)));
    }
}
