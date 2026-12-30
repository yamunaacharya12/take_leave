namespace Take_Leave.Services
{
    /// <summary>
    /// Saves leave documents OUTSIDE wwwroot (App_Data/uploads) so they can never be opened by a
    /// plain URL. Files are only handed out by LeaveDocumentController after a permission check.
    /// </summary>
    public class FileStorageService : IFileStorageService
    {
        public const long MaxBytes = 5 * 1024 * 1024; // 5 MB

        private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png"
        };

        private readonly IWebHostEnvironment _env;

        public FileStorageService(IWebHostEnvironment env)
        {
            _env = env;
        }

        private string SecureFolder => Path.Combine(_env.ContentRootPath, "App_Data", "uploads");

        public async Task<FileSaveResult> SaveLeaveDocumentAsync(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return new FileSaveResult { Success = false, Error = "The selected file is empty." };

            if (file.Length > MaxBytes)
                return new FileSaveResult { Success = false, Error = "The file is larger than 5 MB." };

            var extension = Path.GetExtension(file.FileName);
            if (string.IsNullOrEmpty(extension) || !ContentTypes.ContainsKey(extension))
                return new FileSaveResult { Success = false, Error = "Only PDF, JPG and PNG files are allowed." };

            // The file's real content must match its extension (a renamed .exe is rejected).
            var header = new byte[8];
            int read;
            using (var peek = file.OpenReadStream())
            {
                read = await peek.ReadAsync(header, 0, header.Length);
            }

            if (!MatchesSignature(extension.ToLowerInvariant(), header, read))
                return new FileSaveResult { Success = false, Error = "The file content does not match its type. Upload a real PDF, JPG or PNG." };

            Directory.CreateDirectory(SecureFolder);

            // Random name: nothing the user typed ever becomes part of a path.
            var storedName = Guid.NewGuid().ToString("N") + extension.ToLowerInvariant();
            using (var stream = new FileStream(Path.Combine(SecureFolder, storedName), FileMode.CreateNew))
            {
                await file.CopyToAsync(stream);
            }

            return new FileSaveResult { Success = true, StoredPath = "secure/" + storedName };
        }

        public StoredFile? Resolve(string storedPath)
        {
            if (string.IsNullOrWhiteSpace(storedPath)) return null;

            string physical;
            if (storedPath.StartsWith("secure/", StringComparison.OrdinalIgnoreCase))
            {
                physical = Path.Combine(SecureFolder, Path.GetFileName(storedPath));
            }
            else if (storedPath.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
            {
                // Files saved by the older version. They stay where they are, but are no longer
                // reachable by URL - only through the permission-checked download.
                physical = Path.Combine(_env.WebRootPath ?? string.Empty, "uploads", Path.GetFileName(storedPath));
            }
            else
            {
                return null;
            }

            if (!File.Exists(physical)) return null;

            var ext = Path.GetExtension(physical);
            if (!ContentTypes.TryGetValue(ext, out var contentType)) return null;

            return new StoredFile
            {
                PhysicalPath = physical,
                ContentType = contentType,
                FileName = "leave-document" + ext.ToLowerInvariant()
            };
        }

        private static bool MatchesSignature(string extension, byte[] h, int len)
        {
            switch (extension)
            {
                case ".pdf":  // %PDF-
                    return len >= 5 && h[0] == 0x25 && h[1] == 0x50 && h[2] == 0x44 && h[3] == 0x46 && h[4] == 0x2D;
                case ".jpg":
                case ".jpeg": // FF D8 FF
                    return len >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF;
                case ".png":  // 89 50 4E 47 0D 0A 1A 0A
                    return len >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47
                                    && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A;
                default:
                    return false;
            }
        }
    }
}