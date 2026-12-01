using System.Net;
using System.Security.Claims;
using HaloVision.Api.Auth;

namespace HaloVision.Api.Tests;

// Pure unit tests for the small auth helpers: DeviceTokens and ClaimsPrincipalExtensions.
public class AuthHelpersTests
{
    // A token is 32 random bytes as URL-safe Base64 without padding: 43 characters.
    [Fact]
    public void New_token_is_43_url_safe_characters()
    {
        var token = DeviceTokens.NewToken();

        Assert.Equal(43, token.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", token);
    }

    // Two tokens are never the same.
    [Fact]
    public void New_tokens_are_unique()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => DeviceTokens.NewToken()).ToHashSet();

        Assert.Equal(100, tokens.Count);
    }

    // Hashing is repeatable (so a token can be checked) and gives 64 hex characters (SHA-256).
    [Fact]
    public void Hash_is_deterministic_sha256_hex()
    {
        var first = DeviceTokens.Hash("abc");
        var second = DeviceTokens.Hash("abc");

        Assert.Equal(first, second);
        // Known SHA-256 of "abc".
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", first);
    }

    // Different tokens give different hashes.
    [Fact]
    public void Different_tokens_have_different_hashes()
    {
        Assert.NotEqual(DeviceTokens.Hash("token-a"), DeviceTokens.Hash("token-b"));
    }

    // GetUserId reads the NameIdentifier claim.
    [Fact]
    public void GetUserId_reads_the_account_id()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "user-123") }, "test"));

        Assert.Equal("user-123", user.GetUserId());
    }

    // GetDeviceId / GetDeviceProfileId read the claims DeviceAuthHandler adds.
    [Fact]
    public void Device_claims_are_read_as_numbers()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(DeviceAuthHandler.DeviceIdClaim, "7"),
            new Claim(DeviceAuthHandler.ProfileIdClaim, "42"),
        }, DeviceAuthHandler.SchemeName));

        Assert.Equal(7, user.GetDeviceId());
        Assert.Equal(42, user.GetDeviceProfileId());
    }

    // Missing claims are a programming error and throw, instead of silently using the wrong id.
    [Fact]
    public void Missing_claims_throw()
    {
        var nobody = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.Throws<InvalidOperationException>(() => nobody.GetUserId());
        Assert.Throws<InvalidOperationException>(() => nobody.GetDeviceId());
        Assert.Throws<InvalidOperationException>(() => nobody.GetDeviceProfileId());
    }
}

// Edge cases of the "Authorization" header for the Device login scheme.
public class DeviceAuthHeaderTests
{
    // A Bearer header with no token after it is rejected.
    [Fact]
    public async Task Blank_bearer_token_gets_401()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer    ");

        var response = await client.GetAsync("/api/devices/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Another scheme (e.g. Basic) is ignored by the Device scheme: still 401.
    [Fact]
    public async Task Non_bearer_scheme_gets_401()
    {
        using var factory = new TestAppFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Basic dXNlcjpwYXNz");

        var response = await client.GetAsync("/api/devices/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // "bearer" in lowercase is accepted, like the HTTP spec says schemes are case-insensitive.
    [Fact]
    public async Task Lowercase_bearer_is_accepted()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");
        await TestAppFactory.SaveProfileAsync(athlete, "Athlete One");
        var paired = await factory.PairHeadsetAsync(athlete);
        var token = paired.DefaultRequestHeaders.Authorization!.Parameter!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"bearer {token}");
        var response = await client.GetAsync("/api/devices/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
