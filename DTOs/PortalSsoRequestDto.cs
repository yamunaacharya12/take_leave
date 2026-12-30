namespace Take_Leave.Api.Dtos
{
    /// <summary>
    /// What the portal app sends to POST /api/v1/auth/portal.
    /// The signature is HMAC-SHA256 (lower-case hex) of
    ///   externalId|email|fullName|role|department|semester|phone|timestamp
    /// using SsoSettings:SharedSecret. Missing optional values are an empty string.
    /// "timestamp" is Unix time in seconds; the call must arrive within 5 minutes, once only.
    /// </summary>
    public class PortalSsoRequestDto
    {
        public string ExternalId { get; set; } = string.Empty;   // Student LCID or Employee ID
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;         // "Student" or "Staff"
        public string Department { get; set; } = string.Empty;   // program / faculty / department NAME
        public string? Semester { get; set; }
        public string? Phone { get; set; }
        public long Timestamp { get; set; }
        public string Signature { get; set; } = string.Empty;
    }
}