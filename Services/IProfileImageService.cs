namespace ClassFundTracker.Services;

public interface IProfileImageService
{
    /// <summary>Returns an error message, or null when the file is an acceptable image.</summary>
    string? Validate(IFormFile file);

    /// <summary>Saves the image and returns its path relative to wwwroot.</summary>
    Task<string> SaveAsync(IFormFile file, string userId, CancellationToken ct = default);

    /// <summary>Deletes a previously saved image. Ignores paths that do not belong to this user.</summary>
    void Delete(string userId, string? relativePath);
}
