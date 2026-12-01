using System.Net;
using System.Net.Http.Json;
using HaloVision.Api.Tests;
using HaloVision.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.IntegrationTests;

// Integration scenario 5: profile synchronization and version conflict between the phone (web app)
// and the headset. Components: cookie auth + device auth -> my-profile and sync endpoints -> shared
// validation rules -> EF Core concurrency token -> SQLite.
public class ProfileSyncWorkflowTests
{
    [Fact]
    public async Task Phone_and_headset_edits_sync_and_stale_copies_are_refused()
    {
        using var factory = new TestAppFactory();
        var phone = await factory.CreateAthleteClientAsync("athlete@example.com");
        var profileOnPhone = await SaveProfileAsync(phone, "Sync Athlete");           // server v1
        var headset = await factory.PairHeadsetAsync(phone);

        // 1. Headset downloads v1.
        var headsetCopy = (await headset.GetFromJsonAsync<AthleteProfile>("/api/profile", Json))!;
        Assert.Equal(1, headsetCopy.Version);

        // 2. Phone edits: server becomes v2.
        profileOnPhone.Brightness = 0.6f;
        (await phone.PutAsJsonAsync("/api/my-profile", profileOnPhone, Json)).EnsureSuccessStatusCode();

        // 3. Headset re-syncs, edits offline, uploads v3: accepted.
        headsetCopy = (await headset.GetFromJsonAsync<AthleteProfile>("/api/profile", Json))!;
        Assert.Equal(2, headsetCopy.Version);
        Assert.Equal(0.6f, headsetCopy.Brightness);
        headsetCopy.Contrast = 0.4f;
        headsetCopy.Version = 3;
        var upload = await headset.PutAsJsonAsync("/api/profile", headsetCopy, Json);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        // 4. Phone sees the headset's change (both edits kept).
        var phoneView = (await phone.GetFromJsonAsync<AthleteProfile>("/api/my-profile", Json))!;
        Assert.Equal(3, phoneView.Version);
        Assert.Equal(0.6f, phoneView.Brightness);
        Assert.Equal(0.4f, phoneView.Contrast);

        // 5. Phone edits again (v4) while the headset still holds v3 and also edits (-> v4): conflict.
        phoneView.Notes = "phone wins";
        (await phone.PutAsJsonAsync("/api/my-profile", phoneView, Json)).EnsureSuccessStatusCode();
        headsetCopy.Notes = "headset loses";
        headsetCopy.Version = 4;
        var stale = await headset.PutAsJsonAsync("/api/profile", headsetCopy, Json);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var serverCopy = (await stale.Content.ReadFromJsonAsync<AthleteProfile>(Json))!;
        Assert.Equal("phone wins", serverCopy.Notes);
        Assert.Equal(4, serverCopy.Version);

        // 6. The database agrees, and records that the headset synced.
        using var scope = factory.Services.CreateScope();
        var db = factory.GetDb(scope);
        var row = await db.AthleteProfiles.AsNoTracking().SingleAsync();
        var device = await db.Devices.AsNoTracking().SingleAsync();
        Assert.Equal("phone wins", row.Notes);
        Assert.Equal(4, row.Version);
        Assert.NotNull(device.LastSyncAt);
    }
}
