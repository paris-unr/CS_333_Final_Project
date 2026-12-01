using System.Net;
using System.Net.Http.Json;
using HaloVision.Api.Features.Devices;
using HaloVision.Api.Features.Guidance;
using HaloVision.Api.Features.TestLogs;
using HaloVision.Api.Tests;
using HaloVision.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.IntegrationTests;

// Integration scenarios 6, 7 and 8.
// They share the "GuidanceState" collection because guidance state is static in GuidanceEndpoints.
[Collection(GuidanceStateCollection.Name)]
public class GuidanceAndTestLogWorkflowTests
{
    public GuidanceAndTestLogWorkflowTests()
    {
        ResetGuidanceState();
    }

    private static TestLog NewLog(Guid id, string participant = "P01") => new()
    {
        Id = id,
        StartedAt = DateTime.UtcNow,
        Location = "Practice trail A",
        ParticipantCode = participant,
        Lux = 50000f,
        AvgFps = 28.5f,
        LatencyMs = 95f,
        BatteryStartPct = 90,
        BatteryEndPct = 72,
        SampledIoU = 0.81f,
    };

    private static async Task<bool> PollGuidanceAsync(HttpClient headset) =>
        (await headset.GetFromJsonAsync<GuidanceEndpoints.GuidanceResponse>("/api/devices/guidance", Json))!.Active;

    // Scenario 6: guidance command from the web app reaches only that athlete's headset.
    [Fact]
    public async Task Guidance_command_from_web_app_reaches_only_the_paired_headset()
    {
        using var factory = new TestAppFactory();
        var athleteA = await factory.CreateAthleteClientAsync("a@example.com");
        var athleteB = await factory.CreateAthleteClientAsync("b@example.com");
        await SaveProfileAsync(athleteA, "Athlete A");
        await SaveProfileAsync(athleteB, "Athlete B");
        var headsetA = await factory.PairHeadsetAsync(athleteA);
        var headsetB = await factory.PairHeadsetAsync(athleteB);

        Assert.False(await PollGuidanceAsync(headsetA));

        (await athleteA.PutAsJsonAsync("/api/guidance", new { active = true }, Json)).EnsureSuccessStatusCode();
        Assert.True(await PollGuidanceAsync(headsetA));
        Assert.False(await PollGuidanceAsync(headsetB));      // other athlete unaffected

        (await athleteA.PutAsJsonAsync("/api/guidance", new { active = false }, Json)).EnsureSuccessStatusCode();
        Assert.False(await PollGuidanceAsync(headsetA));
    }

    // Scenario 7: test-log upload, retry safety, attribution by token, and rejected batches.
    [Fact]
    public async Task Test_logs_upload_once_are_attributed_by_token_and_rejected_batches_store_nothing()
    {
        using var factory = new TestAppFactory();
        var athleteA = await factory.CreateAthleteClientAsync("a@example.com");
        var athleteB = await factory.CreateAthleteClientAsync("b@example.com");
        await SaveProfileAsync(athleteA, "Athlete A");
        await SaveProfileAsync(athleteB, "Athlete B");
        var headsetA = await factory.PairHeadsetAsync(athleteA);
        var headsetB = await factory.PairHeadsetAsync(athleteB);
        var deviceA = (await headsetA.GetFromJsonAsync<DeviceEndpoints.DeviceInfo>("/api/devices/me", Json))!;
        var deviceB = (await headsetB.GetFromJsonAsync<DeviceEndpoints.DeviceInfo>("/api/devices/me", Json))!;

        // A rejected batch (athlete cookie, not a headset) stores nothing.
        var rejected = await athleteA.PostAsJsonAsync("/api/test-logs", new[] { NewLog(Guid.NewGuid()) }, Json);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        // Headset A uploads 2 good logs, one repeated in the batch, and one with no id.
        var log1 = NewLog(Guid.NewGuid());
        var log2 = NewLog(Guid.NewGuid());
        var batch = new[] { log1, log2, log1, NewLog(Guid.Empty) };
        var first = await headsetA.PostAsJsonAsync("/api/test-logs", batch, Json);
        var accepted = (await first.Content.ReadFromJsonAsync<TestLogEndpoints.UploadResponse>(Json))!.Accepted;
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(new[] { log1.Id, log2.Id }.Order(), accepted.Order());

        // Wi-Fi drops and the headset resends the same batch: nothing is duplicated.
        var retry = await headsetA.PostAsJsonAsync("/api/test-logs", batch, Json);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);

        // Headset B uploads its own log, even claiming to be device A in the body.
        var logB = NewLog(Guid.NewGuid(), "P02");
        logB.DeviceId = deviceA.DeviceId;
        (await headsetB.PostAsJsonAsync("/api/test-logs", new[] { logB }, Json)).EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var logs = await factory.GetDb(scope).TestLogs.AsNoTracking().ToListAsync();
        Assert.Equal(3, logs.Count);
        Assert.Equal(2, logs.Count(l => l.DeviceId == deviceA.DeviceId));
        Assert.Equal(deviceB.DeviceId, logs.Single(l => l.Id == logB.Id).DeviceId);
        var stored1 = logs.Single(l => l.Id == log1.Id);
        Assert.Equal(0.81f, stored1.SampledIoU);
        Assert.Equal(72, stored1.BatteryEndPct);
    }

    // Scenario 8: end-to-end prototype connectivity, in the order a field session happens.
    [Fact]
    public async Task Full_field_session_from_sign_in_to_log_upload()
    {
        using var factory = new TestAppFactory();

        // Backend is up.
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health")).StatusCode);

        // Guide signs in on the phone and sets up the athlete.
        var phone = await factory.CreateAthleteClientAsync("guide@example.com");
        var profile = await SaveProfileAsync(phone, "Field Athlete");

        // Headset pairs, checks who it belongs to, and downloads the profile.
        var headset = await factory.PairHeadsetAsync(phone);
        var me = (await headset.GetFromJsonAsync<DeviceEndpoints.DeviceInfo>("/api/devices/me", Json))!;
        var downloaded = (await headset.GetFromJsonAsync<AthleteProfile>("/api/profile", Json))!;
        Assert.Equal(profile.ProfileID, me.ProfileId);
        Assert.Equal("Field Athlete", downloaded.Name);

        // Guide starts guidance; headset polls and starts; run happens; guide stops guidance.
        Assert.False(await PollGuidanceAsync(headset));
        (await phone.PutAsJsonAsync("/api/guidance", new { active = true }, Json)).EnsureSuccessStatusCode();
        Assert.True(await PollGuidanceAsync(headset));
        (await phone.PutAsJsonAsync("/api/guidance", new { active = false }, Json)).EnsureSuccessStatusCode();
        Assert.False(await PollGuidanceAsync(headset));

        // Back at base, the headset uploads the run's log.
        var run = NewLog(Guid.NewGuid());
        var upload = await headset.PostAsJsonAsync("/api/test-logs", new[] { run }, Json);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        // Guide signs out; the phone session ends but the headset keeps working.
        Assert.Equal(HttpStatusCode.NoContent, (await phone.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/my-profile")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await headset.GetAsync("/api/devices/me")).StatusCode);

        using var scope = factory.Services.CreateScope();
        var stored = await factory.GetDb(scope).TestLogs.AsNoTracking().SingleAsync();
        Assert.Equal(run.Id, stored.Id);
        Assert.Equal(me.DeviceId, stored.DeviceId);
    }
}
