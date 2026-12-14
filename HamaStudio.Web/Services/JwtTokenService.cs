using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace HamaStudio.Services
{
    /// <summary>Sinh JWT cho REST API (vai trò: Admin hoặc Customer).</summary>
    public static class JwtTokenService
    {
        private static string _secret;
        private static string _issuer;
        private static string _audience;
        private static int _expireMinutes;

        public static void Configure(string secret, string issuer, string audience, int expireMinutes)
        {
            _secret = secret;
            _issuer = issuer;
            _audience = audience;
            _expireMinutes = expireMinutes;
        }

        public static (string Token, DateTime ExpiresAtUtc) Create(int userId, string username, string fullName, string role)
        {
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secret));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            DateTime expires = DateTime.UtcNow.AddMinutes(_expireMinutes);

            var claims = new List<Claim>
            {
                new Claim("sub", userId.ToString()),
                new Claim("uid", userId.ToString()),
                new Claim("unique_name", username ?? ""),
                new Claim("name", string.IsNullOrWhiteSpace(fullName) ? (username ?? "") : fullName),
                new Claim("role", role),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
            };

            var token = new JwtSecurityToken(_issuer, _audience, claims, DateTime.UtcNow.AddSeconds(-5), expires, creds);
            return (new JwtSecurityTokenHandler().WriteToken(token), expires);
        }
    }
}
