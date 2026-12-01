using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HaloVision.Api.Auth;
using HaloVision.Api.Features.Devices;
using HaloVision.Api.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.IntegrationTests;

// Integration scenario 3: pairing-code claim and device authentication.
// Components: athlete cookie auth -> pairing endpoints -> DeviceTokens -> SQLite -> DeviceAuthHandler -> device endpoints.
public class PairingAndDeviceAuthTests
{
    [Fact]
    public async Task Code_from_web_app_pairs_headset_and_token_grants_device_access_only()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete@example.com");
        var profile = await SaveProfileAsync(athlete, "Athlete One");

        // 1. Athlete (web app) creates a one-time code.
        var codeResponse = await athlete.PostAsync("/api/pairing/codes", null);
        Assert.Equal(HttpStatusCode.OK, codeResponse.StatusCode);
        var code = (await codeResponse.Content.ReadFromJsonAsync<CodeResult>(Json))!.Code;

        // 2. The headset (not logged in) claims it and receives a token once.
        var headset = factory.CreateClient();
        var claimResponse = await headset.PostAsJsonAsync("/api/pairing/claim", new { code });
        Assert.Equal(HttpStatusCode.OK, claimResponse.StatusCode);
        var claim = (await claimResponse.Content.ReadFromJsonAsync<ClaimResult>(Json))!;
        Assert.Equal(profile.ProfileID, claim.ProfileId);

        // 3. The database holds the device with only the token's hash, and the code is used up.
        using (var scope = factory.Services.CreateScope())
        {
            var db = factory.GetDb(scope);
            var device = await db.Devices.SingleAsync();
            var storedCode = await db.PairingCodes.SingleAsync(c => c.Code == code);

            Assert.Equal(claim.DeviceId, device.Id);
            Assert.Equal(DeviceTokens.Hash(claim.Token), device.TokenHash);
            Assert.NotNull(storedCode.UsedAt);
        }

        // 4. The token now authenticates the headset on device endpoints.
        headset.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", claim.Token);
        var me = await headset.GetFromJsonAsync<DeviceEndpoints.DeviceInfo>("/api/devices/me", Json);
        Assert.Equal(claim.DeviceId, me!.DeviceId);
        Assert.Equal(profile.ProfileID, me.ProfileId);

        // 5. ...but never as an athlete, and the code can't pair a second headset.
        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.GetAsync("/api/my-profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.PostAsync("/api/pairing/codes", null)).StatusCode);
        var reuse = await factory.CreateClient().PostAsJsonAsync("/api/pairing/claim", new { code });
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
    }

    [Fact]
    public async Task Removing_a_device_row_revokes_its_token()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete@example.com");
        await SaveProfileAsync(athlete, "Athlete One");
        var headset = await factory.PairHeadsetAsync(athlete);
        Assert.Equal(HttpStatusCode.OK, (await headset.GetAsync("/api/devices/me")).StatusCode);

        // Unpair by deleting the device in the database.
        using (var scope = factory.Services.CreateScope())
        {
            await factory.GetDb(scope).Devices.ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.GetAsync("/api/devices/me")).StatusCode);
    }
}
