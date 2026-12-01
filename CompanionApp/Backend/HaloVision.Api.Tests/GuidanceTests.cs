using System.Net;
using System.Net.Http.Json;
using HaloVision.Api.Features.Guidance;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.Tests;

// Tests for the guidance controls:
//   PUT /api/guidance          (athlete cookie)  -> turn guidance on/off for the athlete's profile
//   GET /api/devices/guidance  (headset token)   -> the headset reads the current state
[Collection(GuidanceStateCollection.Name)]
public class GuidanceTests
{
    public GuidanceTests()
    {
        // Guidance state is static, so start every test from "nothing has been set".
        ResetGuidanceState();
    }

    private static Task<HttpResponseMessage> SetGuidanceAsync(HttpClient athlete, bool active) =>
        athlete.PutAsJsonAsync("/api/guidance", new GuidanceEndpoints.GuidanceRequest(active), Json);

    private static async Task<bool> ReadGuidanceAsync(HttpClient headset)
    {
        var state = await headset.GetFromJsonAsync<GuidanceEndpoints.GuidanceResponse>("/api/devices/guidance", Json);
        return state!.Active;
    }

    // An athlete turning guidance on gets back { active: true }.
    [Fact]
    public async Task Athlete_can_turn_guidance_on()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");
        await SaveProfileAsync(athlete, "Athlete One");

        var response = await SetGuidanceAsync(athlete, true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<GuidanceEndpoints.GuidanceResponse>(Json);
        Assert.True(body!.Active);
    }

    // An athlete without a profile has nothing to guide: 404.
    [Fact]
    public async Task Guidance_without_a_profile_is_not_found()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");

        var response = await SetGuidanceAsync(athlete, true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Only a signed-in athlete can change guidance.
    [Fact]
    public async Task Not_signed_in_cannot_set_guidance()
    {
        using var factory = new TestAppFactory();

        var response = await SetGuidanceAsync(factory.CreateClient(), true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A freshly paired headset starts in standby (guidance off).
    [Fact]
    public async Task Headset_defaults_to_standby()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");
        await SaveProfileAsync(athlete, "Athlete One");
        var headset = await factory.PairHeadsetAsync(athlete);

        Assert.False(await ReadGuidanceAsync(headset));
    }

    // The headset sees exactly what its athlete last set: on, then off again.
    [Fact]
    public async Task Headset_follows_its_athletes_guidance_setting()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");
        await SaveProfileAsync(athlete, "Athlete One");
        var headset = await factory.PairHeadsetAsync(athlete);

        await SetGuidanceAsync(athlete, true);
        var afterOn = await ReadGuidanceAsync(headset);

        await SetGuidanceAsync(athlete, false);
        var afterOff = await ReadGuidanceAsync(headset);

        Assert.True(afterOn);
        Assert.False(afterOff);
    }

    // The headset endpoint needs a headset token: an athlete cookie gets 401.
    [Fact]
    public async Task Athlete_cookie_cannot_read_device_guidance()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");

        var response = await athlete.GetAsync("/api/devices/guidance");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A headset token cannot change guidance: only the athlete controls it.
    [Fact]
    public async Task Headset_token_cannot_set_guidance()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete-a@example.com");
        await SaveProfileAsync(athlete, "Athlete One");
        var headset = await factory.PairHeadsetAsync(athlete);

        var response = await SetGuidanceAsync(headset, true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
