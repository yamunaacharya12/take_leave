namespace Take_Leave.Services
{
    public class FileSaveResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        /// <summary>Value to store in LeaveRequest.DocumentUrl, e.g. "secure/3f2c...e1.pdf".</summary>
        public string? StoredPath { get; set; }
    }

    public class StoredFile
    {
        public string PhysicalPath { get; set; } = string.Empty;
        public string ContentType { get; set; } = "application/octet-stream";
        public string FileName { get; set; } = string.Empty;
    }

    public interface IFileStorageService
    {
        Task<FileSaveResult> SaveLeaveDocumentAsync(IFormFile file);

        /// <summary>Finds a stored document (new "secure/..." files and old "/uploads/..." files). Null if missing.</summary>
        StoredFile? Resolve(string storedPath);
    }
}