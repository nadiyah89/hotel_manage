using Microsoft.AspNetCore.Http;

namespace Dotnetdashboard.Application.Helpers
{
    /// <summary>
    /// Centralised file upload validation to prevent malicious or oversized uploads.
    /// </summary>
    public static class FileUploadValidator
    {
        private static readonly HashSet<string> AllowedImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/jpg",
            "image/png",
            "image/webp",
            "image/gif"
        };

        private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp",
            ".gif"
        };

        // Maximum 5 MB per image
        private const long MaxImageSizeBytes = 5 * 1024 * 1024;

        /// <summary>
        /// Validates that the uploaded file is a permitted image type and within size limits.
        /// Returns null if valid, or an error message string if invalid.
        /// </summary>
        public static string? ValidateImage(IFormFile? file)
        {
            if (file == null || file.Length == 0)
                return null; // Optional file -- no file is not an error

            if (file.Length > MaxImageSizeBytes)
                return $"File '{file.FileName}' exceeds the maximum allowed size of 5 MB.";

            var extension = Path.GetExtension(file.FileName);
            if (!AllowedImageExtensions.Contains(extension))
                return $"File '{file.FileName}' has an unsupported extension. Allowed: JPG, PNG, WEBP, GIF.";

            if (!AllowedImageMimeTypes.Contains(file.ContentType))
                return $"File '{file.FileName}' has an unsupported content type. Only image files are allowed.";

            return null; // Valid
        }

        /// <summary>
        /// Validates multiple image files. Returns all validation errors joined, or null if all valid.
        /// </summary>
        public static string? ValidateImages(params IFormFile?[] files)
        {
            var errors = files
                .Select(ValidateImage)
                .Where(error => error != null)
                .ToList();
            return errors.Any() ? string.Join(" ", errors) : null;
        }
    }
}
