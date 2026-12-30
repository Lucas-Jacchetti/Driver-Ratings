using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using backend.Domain.Entities;
using backend.Domain.Interfaces;
using Microsoft.IdentityModel.Tokens;

namespace backend.Feature.Auth;

public class TokenGenerator : IJwtTokenGenerator
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    public TokenGenerator(IConfiguration configuration, IHostEnvironment environment)
    {
        _configuration = configuration;
        _environment = environment;
    }

    public static string ResolveIssuer(IConfiguration configuration) =>
        configuration["Jwt:Issuer"] ?? "driver-ratings-api";

    // O nome do ambiente entra na audience: um token emitido em Development
    // não é aceito em Production, mesmo que o segredo seja o mesmo por engano.
    public static string ResolveAudience(IConfiguration configuration, IHostEnvironment environment) =>
        $"{configuration["Jwt:Audience"] ?? "driver-ratings-web"}:{environment.EnvironmentName}";

    public string GenerateToken(User user)
    {
        var jwtSecret = _configuration["Jwt:Secret"]
            ?? throw new InvalidOperationException("Jwt:Secret não configurado.");

        // O papel vai no token só como informação. A autorização usa o papel
        // lido do banco a cada requisição (ver OnTokenValidated no Program.cs).
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Role, user.UserRoles.ToString())
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: ResolveIssuer(_configuration),
            audience: ResolveAudience(_configuration, _environment),
            claims: claims,
            expires: DateTime.UtcNow.Add(Lifetime),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
