using System.Net;
using System.Net.Http.Json;
using HaloVision.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HaloVision.Api.Tests;

// Tests for DevDataSeeder (the fake athlete created in a Development database)
// and for small app-level behaviour in Program.cs.
public class DevDataSeederTests
{
    // An empty database gets exactly one fake athlete and its profile.
    [Fact]
    public async Task Seeds_one_sample_athlete_into_an_empty_database()
    {
        using var factory = new TestAppFactory();
        using var scope = factory.Services.CreateScope();

        await DevDataSeeder.SeedAsync(scope.ServiceProvider);

        var db = factory.GetDb(scope);
        var account = await db.Users.SingleAsync();
        var profile = await db.AthleteProfiles.SingleAsync();
        Assert.Equal(DevDataSeeder.AthleteEmail, account.Email);
        Assert.Equal("Sample Athlete", profile.Name);
        Assert.Equal(account.Id, db.Entry(profile).Property(AppDbContext.UserIdColumn).CurrentValue);
    }

    // Running the seeder again (e.g. restarting the server) adds nothing.
    [Fact]
    public async Task Seeding_twice_does_not_add_duplicates()
    {
        using var factory = new TestAppFactory();

        using (var scope = factory.Services.CreateScope())
        {
            await DevDataSeeder.SeedAsync(scope.ServiceProvider);
        }
        using (var scope = factory.Services.CreateScope())
        {
            await DevDataSeeder.SeedAsync(scope.ServiceProvider);

            var db = factory.GetDb(scope);
            Assert.Equal(1, await db.Users.CountAsync());
            Assert.Equal(1, await db.AthleteProfiles.CountAsync());
        }
    }

    // The seeder leaves an existing database alone, even if it was created another way.
    [Fact]
    public async Task Database_with_an_account_is_not_seeded()
    {
        using var factory = new TestAppFactory();
        await factory.CreateAthleteClientAsync("real-athlete@example.com");

        using var scope = factory.Services.CreateScope();
        await DevDataSeeder.SeedAsync(scope.ServiceProvider);

        var db = factory.GetDb(scope);
        Assert.False(await db.Users.AnyAsync(u => u.Email == DevDataSeeder.AthleteEmail));
        Assert.Equal(0, await db.AthleteProfiles.CountAsync());
    }

    // /health answers with a small JSON body the headset can check.
    [Fact]
    public async Task Health_reports_ok_status()
    {
        using var factory = new TestAppFactory();

        var body = await factory.CreateClient().GetFromJsonAsync<Dictionary<string, string>>("/health");

        Assert.Equal("ok", body!["status"]);
    }

    // Logging out without being signed in is refused (there is no session to end).
    [Fact]
    public async Task Logout_when_not_signed_in_gets_401()
    {
        using var factory = new TestAppFactory();

        var response = await factory.CreateClient().PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A wrong password does not sign the athlete in.
    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        using var factory = new TestAppFactory();
        await factory.CreateAthleteClientAsync("athlete-a@example.com");

        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/auth/login?useCookies=true",
            new { email = "athlete-a@example.com", password = "Wrong-Password1!" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
