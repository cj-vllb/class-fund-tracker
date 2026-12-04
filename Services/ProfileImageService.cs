namespace ClassFundTracker.Services;

public class ProfileImageService : IProfileImageService
{
    public const long MaxBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private static readonly HashSet<string> AllowedContentTypes =
        new(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/webp" };

    private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private readonly IWebHostEnvironment _env;

    public ProfileImageService(IWebHostEnvironment env) => _env = env;

    public string? Validate(IFormFile file)
    {
        if (file.Length == 0) return "The selected image is empty.";
        if (file.Length > MaxBytes) return "Image must be 2 MB or smaller.";

        var extension = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(extension) || !AllowedContentTypes.Contains(file.ContentType))
            return "Choose a JPG, PNG or WebP image.";

        // Check the real file signature, not just the name the browser reported.
        return DetectExtension(file) is null
            ? "That file is not a valid JPG, PNG or WebP image."
            : null;
    }

    public async Task<string> SaveAsync(IFormFile file, string userId, CancellationToken ct = default)
    {
        var extension = DetectExtension(file)
            ?? throw new InvalidOperationException("Unsupported image type.");

        var folder = Path.Combine(_env.WebRootPath, "uploads", "profiles", userId);
        Directory.CreateDirectory(folder);

        // Never trust the uploaded file name: always generate our own.
        var fileName = Guid.NewGuid().ToString("N") + extension;

        await using (var stream = new FileStream(Path.Combine(folder, fileName), FileMode.CreateNew))
        {
            await file.CopyToAsync(stream, ct);
        }

        return $"uploads/profiles/{userId}/{fileName}";
    }

    public void Delete(string userId, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return;
        if (!relativePath.StartsWith($"uploads/profiles/{userId}/", StringComparison.Ordinal)) return;

        var userFolder = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads", "profiles", userId))
                         + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(_env.WebRootPath,
                         relativePath.Replace('/', Path.DirectorySeparatorChar)));

        // Stay inside this user's own folder (blocks "..\" tricks).
        if (!fullPath.StartsWith(userFolder, StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            if (File.Exists(fullPath)) File.Delete(fullPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Reads the first bytes of the file and returns ".jpg", ".png" or ".webp" (or null).
    private static string? DetectExtension(IFormFile file)
    {
        Span<byte> header = stackalloc byte[12];
        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return ".jpg";

        if (read >= 8 && header[..8].SequenceEqual(PngSignature))
            return ".png";

        if (read >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return ".webp";

        return null;
    }
}
