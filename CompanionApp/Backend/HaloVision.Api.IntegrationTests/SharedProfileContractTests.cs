using System.Net.Http.Json;
using System.Text.Json;
using HaloVision.Api.Tests;
using HaloVision.Shared;
using static HaloVision.Api.Tests.TestAppFactory;

namespace HaloVision.Api.IntegrationTests;

// Integration scenario 4: shared profile compatibility.
// The web app (TypeScript), the backend and the headset (Unity, HaloVision.Shared) must agree on
// the AthleteProfile JSON. This test sends a profile in as the web app, downloads it as the headset,
// and checks names, enum text and every value survive the round trip.
public class SharedProfileContractTests
{
    // Field names of the AthleteProfile interface in CompanionApp/Web/src/api.ts.
    // If someone renames a C# property, this list (and the web app) must change too.
    private static readonly string[] WebAppFieldNames =
    [
        "profileID", "name", "visionLossType", "severity", "affectedEye", "height",
        "skillLevel", "surfaceMode", "cueMode", "overlayColor", "colorPalette",
        "brightness", "contrast", "audioOn", "audioVolume", "notes", "version", "updatedAt",
    ];

    [Fact]
    public async Task Profile_saved_by_web_app_round_trips_to_headset_unchanged()
    {
        using var factory = new TestAppFactory();
        var athlete = await factory.CreateAthleteClientAsync("athlete@example.com");

        // Every field set to a non-default value, so a dropped field can't pass by accident.
        var sent = new AthleteProfile
        {
            Name = "Contract Athlete",
            VisionLossType = VisionLossType.Central,
            Severity = Severity.Severe,
            AffectedEye = AffectedEye.Left,
            Height = 1.91f,
            SkillLevel = SkillLevel.Advanced,
            SurfaceMode = SurfaceMode.Snow,
            CueMode = CueMode.Audio,
            OverlayColor = "#00FF88",
            ColorPalette = ColorPalette.Deuteranopia,
            Brightness = 0.25f,
            Contrast = 0.75f,
            AudioOn = false,
            AudioVolume = 0.33f,
            Notes = "Round-trip check",
        };
        (await athlete.PutAsJsonAsync("/api/my-profile", sent, Json)).EnsureSuccessStatusCode();

        var headset = await factory.PairHeadsetAsync(athlete);
        var rawJson = await headset.GetStringAsync("/api/profile");

        // 1. The JSON has exactly the web app's field names, and enums are sent as text.
        using var doc = JsonDocument.Parse(rawJson);
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.Equal(WebAppFieldNames.OrderBy(n => n).ToArray(), names);
        Assert.Equal("Central", doc.RootElement.GetProperty("visionLossType").GetString());
        Assert.Equal("Deuteranopia", doc.RootElement.GetProperty("colorPalette").GetString());

        // 2. The headset's shared class reads every value back.
        var received = JsonSerializer.Deserialize<AthleteProfile>(rawJson, Json)!;
        Assert.Equal(sent.Name, received.Name);
        Assert.Equal(sent.VisionLossType, received.VisionLossType);
        Assert.Equal(sent.Severity, received.Severity);
        Assert.Equal(sent.AffectedEye, received.AffectedEye);
        Assert.Equal(sent.Height, received.Height);
        Assert.Equal(sent.SkillLevel, received.SkillLevel);
        Assert.Equal(sent.SurfaceMode, received.SurfaceMode);
        Assert.Equal(sent.CueMode, received.CueMode);
        Assert.Equal(sent.OverlayColor, received.OverlayColor);
        Assert.Equal(sent.ColorPalette, received.ColorPalette);
        Assert.Equal(sent.Brightness, received.Brightness);
        Assert.Equal(sent.Contrast, received.Contrast);
        Assert.Equal(sent.AudioOn, received.AudioOn);
        Assert.Equal(sent.AudioVolume, received.AudioVolume);
        Assert.Equal(sent.Notes, received.Notes);

        // 3. Derived headset math works on the downloaded copy.
        Assert.Equal(1.91f * AthleteProfile.EyeHeightRatio, received.EyeHeight(), 4);
    }

    [Fact]
    public void Shared_defaults_serialize_to_the_web_apps_empty_profile()
    {
        // Mirrors emptyProfile() in CompanionApp/Web/src/api.ts.
        var json = JsonSerializer.SerializeToElement(new AthleteProfile(), Json);

        Assert.Equal("Peripheral", json.GetProperty("visionLossType").GetString());
        Assert.Equal("Mild", json.GetProperty("severity").GetString());
        Assert.Equal("Both", json.GetProperty("affectedEye").GetString());
        Assert.Equal(1.6, json.GetProperty("height").GetDouble(), 3);
        Assert.Equal("Beginner", json.GetProperty("skillLevel").GetString());
        Assert.Equal("Paved", json.GetProperty("surfaceMode").GetString());
        Assert.Equal("Overlay", json.GetProperty("cueMode").GetString());
        Assert.Equal("#2F7CF6", json.GetProperty("overlayColor").GetString());
        Assert.Equal("Standard", json.GetProperty("colorPalette").GetString());
        Assert.Equal(1.0, json.GetProperty("brightness").GetDouble());
        Assert.Equal(1.0, json.GetProperty("contrast").GetDouble());
        Assert.True(json.GetProperty("audioOn").GetBoolean());
        Assert.Equal(1.0, json.GetProperty("audioVolume").GetDouble());
        Assert.Equal(1, json.GetProperty("version").GetInt32());
    }
}
