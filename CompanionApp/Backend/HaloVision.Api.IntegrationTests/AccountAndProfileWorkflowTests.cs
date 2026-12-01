using System.Net;
using System.Net.Http.Json;
using HaloVision.Api.Data;
using HaloVision.Api.Tests;
using HaloVision.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.IntegrationTests;

// Integration scenario 1 + 2: account registration and the authenticated profile workflow.
// Components: Identity endpoints -> cookie auth -> /api/my-profile -> validation rules -> EF Core -> SQLite.
public class AccountAndProfileWorkflowTests
{
    [Fact]
    public async Task Register_sign_in_create_update_and_persist_profile()
    {
        using var factory = new TestAppFactory();
        var athlete = factory.CreateClient();
        const string email = "integration-athlete@example.com";
        const string password = "Integration-Pass1!";

        // 1. Register and sign in exactly like the web app does (cookie login).
        (await athlete.PostAsJsonAsync("/api/auth/register", new { email, password })).EnsureSuccessStatusCode();
        (await athlete.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email, password })).EnsureSuccessStatusCode();

        // 2. A brand-new account has no profile yet.
        Assert.Equal(HttpStatusCode.NotFound, (await athlete.GetAsync("/api/my-profile")).StatusCode);

        // 3. Create the profile through the API (the same JSON the web form sends).
        var create = await athlete.PutAsJsonAsync("/api/my-profile", new AthleteProfile
        {
            Name = "Integration Athlete",
            Height = 1.82f,
            SurfaceMode = SurfaceMode.Dirt,
            CueMode = CueMode.Both,
            OverlayColor = "#FFAA00",
        }, Json);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = (await create.Content.ReadFromJsonAsync<AthleteProfile>(Json))!;
        Assert.Equal(1, created.Version);

        // 4. An invalid update is rejected and does not change anything.
        var invalid = await athlete.PutAsJsonAsync("/api/my-profile",
            new AthleteProfile { Name = "Integration Athlete", Height = 3.0f }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // 5. A valid update raises the version.
        created.Notes = "Prefers audio cues on dirt.";
        created.AudioVolume = 0.4f;
        var update = await athlete.PutAsJsonAsync("/api/my-profile", created, Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = (await update.Content.ReadFromJsonAsync<AthleteProfile>(Json))!;
        Assert.Equal(2, updated.Version);

        // 6. Read straight from SQLite (a fresh scope, not the API) to prove it really persisted
        //    and is linked to the right Identity account.
        using (var scope = factory.Services.CreateScope())
        {
            var db = factory.GetDb(scope);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var account = await users.FindByEmailAsync(email);
            var row = await db.AthleteProfiles.SingleAsync(p => p.ProfileID == created.ProfileID);

            Assert.NotNull(account);
            Assert.Equal("Prefers audio cues on dirt.", row.Notes);
            Assert.Equal(0.4f, row.AudioVolume);
            Assert.Equal(1.82f, row.Height);
            Assert.Equal(SurfaceMode.Dirt, row.SurfaceMode);
            Assert.Equal(2, row.Version);
            Assert.Equal(account!.Id, db.Entry(row).Property(AppDbContext.UserIdColumn).CurrentValue);
        }

        // 7. After logout the same client is no longer allowed in.
        Assert.Equal(HttpStatusCode.NoContent, (await athlete.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await athlete.GetAsync("/api/my-profile")).StatusCode);
    }

    [Fact]
    public async Task Two_athletes_profiles_stay_isolated_end_to_end()
    {
        using var factory = new TestAppFactory();
        var athleteA = await factory.CreateAthleteClientAsync("a@example.com");
        var athleteB = await factory.CreateAthleteClientAsync("b@example.com");

        var profileA = await SaveProfileAsync(athleteA, "Athlete A");
        var profileB = await SaveProfileAsync(athleteB, "Athlete B");

        // B edits B's profile several times; A's row is untouched.
        for (var i = 0; i < 3; i++)
        {
            profileB.Notes = $"edit {i}";
            (await athleteB.PutAsJsonAsync("/api/my-profile", profileB, Json)).EnsureSuccessStatusCode();
        }

        var readA = (await athleteA.GetFromJsonAsync<AthleteProfile>("/api/my-profile", Json))!;
        var readB = (await athleteB.GetFromJsonAsync<AthleteProfile>("/api/my-profile", Json))!;

        Assert.NotEqual(profileA.ProfileID, profileB.ProfileID);
        Assert.Equal("Athlete A", readA.Name);
        Assert.Equal(1, readA.Version);
        Assert.Equal("edit 2", readB.Notes);
        Assert.Equal(4, readB.Version);
    }
}
