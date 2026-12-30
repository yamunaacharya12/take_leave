using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Take_Leave.Api.Dtos;

namespace Take_Leave.Api.Auth
{
    public class PortalVerifyResult
    {
        public bool Ok { get; set; }
        public int StatusCode { get; set; } = 200;
        public string? Error { get; set; }

        public static PortalVerifyResult Fail(int code, string error) => new() { Ok = false, StatusCode = code, Error = error };
    }

    public interface IPortalSignatureVerifier
    {
        PortalVerifyResult Verify(PortalSsoRequestDto request);

        /// <summary>The exact text that is signed (also used by the documentation/tests).</summary>
        string Canonical(PortalSsoRequestDto request);
    }

    public class PortalSignatureVerifier : IPortalSignatureVerifier
    {
        private static readonly TimeSpan AllowedClockDifference = TimeSpan.FromMinutes(5);
        private readonly IConfiguration _configuration;
        private readonly IMemoryCache _cache;

        public PortalSignatureVerifier(IConfiguration configuration, IMemoryCache cache)
        {
            _configuration = configuration;
            _cache = cache;
        }

        public string Canonical(PortalSsoRequestDto r)
            => string.Join("|",
                r.ExternalId.Trim(),
                r.Email.Trim().ToLowerInvariant(),
                r.FullName.Trim(),
                r.Role.Trim(),
                r.Department.Trim(),
                (r.Semester ?? string.Empty).Trim(),
                (r.Phone ?? string.Empty).Trim(),
                r.Timestamp.ToString());

        public PortalVerifyResult Verify(PortalSsoRequestDto r)
        {
            var secret = _configuration["SsoSettings:SharedSecret"];
            if (string.IsNullOrWhiteSpace(secret))
            {
                return PortalVerifyResult.Fail(503, "Portal sign-in is not configured on this server (SsoSettings:SharedSecret is empty).");
            }

            // A '|' inside a value would make the signed text ambiguous.
            var fields = new[] { r.ExternalId, r.Email, r.FullName, r.Role, r.Department, r.Semester ?? "", r.Phone ?? "" };
            if (fields.Any(f => f != null && f.Contains('|')))
            {
                return PortalVerifyResult.Fail(400, "Values must not contain the '|' character.");
            }

            if (string.IsNullOrWhiteSpace(r.ExternalId) || string.IsNullOrWhiteSpace(r.Email) ||
                string.IsNullOrWhiteSpace(r.FullName) || string.IsNullOrWhiteSpace(r.Role) ||
                string.IsNullOrWhiteSpace(r.Department) || string.IsNullOrWhiteSpace(r.Signature))
            {
                return PortalVerifyResult.Fail(400, "externalId, email, fullName, role, department and signature are required.");
            }

            DateTimeOffset sentAt;
            try { sentAt = DateTimeOffset.FromUnixTimeSeconds(r.Timestamp); }
            catch (ArgumentOutOfRangeException) { return PortalVerifyResult.Fail(400, "Invalid timestamp."); }

            if ((DateTimeOffset.UtcNow - sentAt).Duration() > AllowedClockDifference)
            {
                return PortalVerifyResult.Fail(401, "The request has expired. Check that both servers' clocks are correct.");
            }

            byte[] provided;
            try { provided = Convert.FromHexString(r.Signature.Trim()); }
            catch (FormatException) { return PortalVerifyResult.Fail(401, "Invalid signature."); }

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(Canonical(r)));

            if (!CryptographicOperations.FixedTimeEquals(expected, provided))
            {
                return PortalVerifyResult.Fail(401, "Invalid signature.");
            }

            // One-time use: the same signed request cannot be replayed.
            var cacheKey = "portal-sig:" + Convert.ToHexString(expected);
            if (_cache.TryGetValue(cacheKey, out _))
            {
                return PortalVerifyResult.Fail(401, "This request has already been used.");
            }
            _cache.Set(cacheKey, true, TimeSpan.FromMinutes(11));

            return new PortalVerifyResult { Ok = true };
        }
    }
}