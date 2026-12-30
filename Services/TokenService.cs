using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Take_Leave.Models;

namespace Take_Leave.Api.Auth
{
    public interface ITokenService
    {
        (string Token, DateTime ExpiresAtUtc) Create(ApplicationUser user, IEnumerable<string> roles);
    }

    public class TokenService : ITokenService
    {
        private readonly JwtSettings _jwt;

        public TokenService(JwtSettings jwt)
        {
            _jwt = jwt;
        }

        public (string Token, DateTime ExpiresAtUtc) Create(ApplicationUser user, IEnumerable<string> roles)
        {
            var expires = DateTime.UtcNow.AddMinutes(_jwt.ExpiryMinutes);

            // Short claim names on purpose: "sub", "name", "role"... (Program.cs reads them the same way)
            var claims = new List<Claim>
            {
                new("sub", user.Id),
                new("name", user.FullName ?? string.Empty),
                new("email", user.Email ?? string.Empty),
                new("ext_id", user.EmployeeId ?? string.Empty)
            };
            claims.AddRange(roles.Select(r => new Claim("role", r)));

            var descriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Issuer = _jwt.Issuer,
                Audience = _jwt.Audience,
                NotBefore = DateTime.UtcNow,
                Expires = expires,
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(_jwt.KeyBytes), SecurityAlgorithms.HmacSha256)
            };

            return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
        }
    }
}