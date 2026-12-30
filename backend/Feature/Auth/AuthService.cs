using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using backend.Domain.Common;
using backend.Domain.Entities;
using backend.Domain.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;

namespace backend.Feature.Auth;

public class AuthService : IAuthService
{
    private const string GoogleKeysCacheKey = "google-signing-keys";
    private static readonly TimeSpan GoogleKeysCacheDuration = TimeSpan.FromHours(1);

    private readonly IUserService _userService;
    private readonly IConfiguration _configuration;
    private readonly IJwtTokenGenerator _tokenGenerator;
    private readonly ILogger<AuthService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;

    public AuthService(
        IUserService userService,
        IConfiguration configuration,
        IJwtTokenGenerator tokenGenerator,
        ILogger<AuthService> logger,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache)
    {
        _userService = userService;
        _configuration = configuration;
        _tokenGenerator = tokenGenerator;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
    }

    public async Task<Result<AuthResult>> LoginWithGoogleAsync(string idToken)
    {
        try
        {
            var clientId = _configuration["Google:ClientId"]
                ?? throw new InvalidOperationException("Google:ClientId não configurado.");

            ClaimsPrincipal principal;
            try
            {
                principal = ValidateGoogleToken(idToken, clientId, await GetGoogleSigningKeysAsync(forceRefresh: false));
            }
            catch (SecurityTokenSignatureKeyNotFoundException)
            {
                // O Google trocou as chaves depois do último cache: busca de novo uma vez.
                principal = ValidateGoogleToken(idToken, clientId, await GetGoogleSigningKeysAsync(forceRefresh: true));
            }

            var subject = principal.FindFirst("sub")?.Value
                ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? throw new SecurityTokenException("Google token sem subject.");

            var emailVerified = principal.FindFirst("email_verified")?.Value;
            if (!string.Equals(emailVerified, "true", StringComparison.OrdinalIgnoreCase))
            {
                return Result<AuthResult>.Failure("Google account email is not verified.");
            }

            var payload = new GooglePayload(
                subject,
                principal.FindFirst("name")?.Value
                    ?? principal.FindFirst(ClaimTypes.Name)?.Value
                    ?? string.Empty,
                principal.FindFirst("email")?.Value
                    ?? principal.FindFirst(ClaimTypes.Email)?.Value
                    ?? string.Empty);

            return await CreateAuthResultAsync(payload);
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Google certificate request timed out.");
            return Result<AuthResult>.Failure("Google authentication timed out.");
        }
        catch (SecurityTokenException ex)
        {
            _logger.LogWarning("Invalid Google ID token. Type: {ExType}", ex.GetType().Name);
            return Result<AuthResult>.Failure("Invalid Google token.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fail to validade Google ID token. Type: {ExType}", ex.GetType().Name);
            return Result<AuthResult>.Failure("Invalid Google token.");
        }
    }

    private static ClaimsPrincipal ValidateGoogleToken(string idToken, string clientId, IEnumerable<SecurityKey> signingKeys)
    {
        return new JwtSecurityTokenHandler().ValidateToken(idToken, new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateIssuer = true,
            ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
            ValidateAudience = true,
            ValidAudience = clientId,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        }, out _);
    }

    private async Task<IList<SecurityKey>> GetGoogleSigningKeysAsync(bool forceRefresh)
    {
        if (!forceRefresh && _cache.TryGetValue(GoogleKeysCacheKey, out IList<SecurityKey>? cached) && cached is not null)
        {
            return cached;
        }

        var httpClient = _httpClientFactory.CreateClient("google-certificates");
        var certificatesJson = await httpClient.GetStringAsync("https://www.googleapis.com/oauth2/v3/certs");
        var keys = new JsonWebKeySet(certificatesJson).GetSigningKeys();

        _cache.Set(GoogleKeysCacheKey, keys, GoogleKeysCacheDuration);
        return keys;
    }

    private async Task<Result<AuthResult>> CreateAuthResultAsync(GooglePayload payload)
    {
        var user = await _userService.GetByGoogleIdAsync(payload.Subject);

        if (user is null)
        {
            var newUser = new User
            {
                Name = payload.Name,
                Email = payload.Email,
                GoogleId = payload.Subject
            };

            var creationResult = await _userService.CreateAsync(newUser);
            if (!creationResult.IsSuccess)
            {
                return Result<AuthResult>.Failure(creationResult.Error!);
            }

            user = creationResult.Value;
        }

        var token = _tokenGenerator.GenerateToken(user!);

        return Result<AuthResult>.Success(new AuthResult(token, user!));
    }

    private sealed record GooglePayload(string Subject, string Name, string Email);
}
