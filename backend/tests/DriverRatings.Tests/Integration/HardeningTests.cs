using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using backend.Data;
using backend.Domain.Roles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace DriverRatings.Tests.Integration;

[Collection("Integration")]
public class HardeningTests : ApiTestBase
{
    public HardeningTests(IntegrationTestFactory factory) : base(factory) { }

    [Fact]
    public async Task DemotedAdmin_LosesAdminAccessImmediately()
    {
        await ResetAsync();
        var (user, token) = await Factory.CreateUserAsync(role: UserRoles.Admin);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Users
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.UserRoles, UserRoles.User));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await Client(token).GetAsync("/api/User")).StatusCode);
    }

    [Fact]
    public async Task DeletedUser_TokenIsRejected()
    {
        await ResetAsync();
        var (user, token) = await Factory.CreateUserAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(token).GetAsync("/api/User/me")).StatusCode);
    }

    [Fact]
    public async Task TokenWithoutIssuerAndAudience_IsRejected()
    {
        await ResetAsync();
        var (user, _) = await Factory.CreateUserAsync(role: UserRoles.Admin);

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(IntegrationTestFactory.JwtSecret));
        var legacyToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(legacyToken).GetAsync("/api/User/me")).StatusCode);
    }

    [Fact]
    public async Task SpoofedForwardedFor_DoesNotBypassLoginRateLimit()
    {
        await ResetAsync();
        var client = Client();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 6; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/google")
            {
                Content = JsonContent.Create(new { idToken = "invalid" })
            };
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i + 1}");
            statuses.Add((await client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task Responses_CarrySecurityHeaders()
    {
        await ResetAsync();
        var response = await Client().GetAsync("/api/Community");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Theory]
    [InlineData("http://example.com/a.png", HttpStatusCode.BadRequest)]
    [InlineData("javascript:alert(1)", HttpStatusCode.BadRequest)]
    [InlineData("https://example.com/a.png", HttpStatusCode.Created)]
    public async Task CreateCommunity_ValidatesImgUrl(string imgUrl, HttpStatusCode expected)
    {
        await ResetAsync();
        var (_, token) = await Factory.CreateUserAsync();

        var response = await Client(token).PostAsJsonAsync("/api/Community", new
        {
            name = "Img",
            description = "test",
            isPublic = true,
            imgUrl
        });

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task CommunityPaging_IsClamped()
    {
        await ResetAsync();
        var response = await Client().GetFromJsonAsync<PageInfo>("/api/Community?page=0&pageSize=100000");

        Assert.NotNull(response);
        Assert.Equal(1, response!.Page);
        Assert.Equal(100, response.PageSize);
    }

    [Fact]
    public async Task RaceRatings_TooManyItems_Returns400()
    {
        await ResetAsync();
        var (_, token) = await Factory.CreateUserAsync();

        var ratings = Enumerable.Range(0, 51)
            .Select(_ => new { driverRaceResultId = Guid.NewGuid(), score = 5m })
            .ToList();

        var response = await Client(token).PostAsJsonAsync("/api/Rating/race", new
        {
            raceId = Guid.NewGuid(),
            ratings
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record PageInfo(int Page, int PageSize);
}
