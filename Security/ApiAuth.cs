using System.Security.Cryptography;

namespace Take_Leave.Api.Auth
{
    public static class ApiAuth
    {
        /// <summary>Authentication scheme used by every /api endpoint (the web pages keep using cookies).</summary>
        public const string Scheme = "Bearer";
    }

    /// <summary>
    /// Token settings from appsettings ("Jwt": { "Key", "Issuer", "Audience", "ExpiryMinutes" }).
    /// If no key (32+ characters) is configured, a random one is created at startup: the API works,
    /// but every token stops being valid when the application restarts. Set Jwt:Key for real use.
    /// </summary>
    public class JwtSettings
    {
        public byte[] KeyBytes { get; init; } = Array.Empty<byte>();
        public string Issuer { get; init; } = "Take-Leave";
        public string Audience { get; init; } = "Take-Leave-App";
        public int ExpiryMinutes { get; init; } = 60;
        public bool IsEphemeralKey { get; init; }

        public static JwtSettings From(IConfiguration configuration)
        {
            var key = configuration["Jwt:Key"];
            bool ephemeral = string.IsNullOrWhiteSpace(key) || key.Length < 32;

            return new JwtSettings
            {
                KeyBytes = ephemeral
                    ? RandomNumberGenerator.GetBytes(48)
                    : System.Text.Encoding.UTF8.GetBytes(key!),
                Issuer = configuration["Jwt:Issuer"] ?? "Take-Leave",
                Audience = configuration["Jwt:Audience"] ?? "Take-Leave-App",
                ExpiryMinutes = Math.Clamp(configuration.GetValue("Jwt:ExpiryMinutes", 60), 5, 1440),
                IsEphemeralKey = ephemeral
            };
        }
    }
}