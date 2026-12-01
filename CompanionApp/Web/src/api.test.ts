import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError, apiRequest, emptyProfile, toProfileInput } from "./api";

// Unit tests for the web app's API helpers (src/api.ts).
// Run from CompanionApp/Web with: npm test

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("emptyProfile", () => {
  // A new profile on the web app must start with the same defaults as
  // AthleteProfile.cs in HaloVision.Shared, or the phone and headset disagree.
  it("matches the defaults in the shared C# AthleteProfile", () => {
    const profile = emptyProfile();

    expect(profile.visionLossType).toBe("Peripheral");
    expect(profile.severity).toBe("Mild");
    expect(profile.affectedEye).toBe("Both");
    expect(profile.height).toBe(1.6);
    expect(profile.skillLevel).toBe("Beginner");
    expect(profile.surfaceMode).toBe("Paved");
    expect(profile.cueMode).toBe("Overlay");
    expect(profile.overlayColor).toBe("#2F7CF6");
    expect(profile.colorPalette).toBe("Standard");
    expect(profile.brightness).toBe(1);
    expect(profile.contrast).toBe(1);
    expect(profile.audioOn).toBe(true);
    expect(profile.audioVolume).toBe(1);
    expect(profile.version).toBe(1);
  });
});

describe("toProfileInput", () => {
  // The server owns profileID, version and updatedAt, so the form never sends them.
  it("removes the fields the server controls", () => {
    const input = toProfileInput({ ...emptyProfile(), profileID: 7, version: 3, name: "P03" });

    expect(input).not.toHaveProperty("profileID");
    expect(input).not.toHaveProperty("version");
    expect(input).not.toHaveProperty("updatedAt");
    expect(input.name).toBe("P03");
  });
});

describe("apiRequest", () => {
  // Success case: a 200 answer comes back as parsed JSON, and the request
  // carries the sign-in cookie and a JSON content type.
  it("returns the parsed body on success", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ status: "ok" }), { status: 200 }),
    );
    vi.stubGlobal("fetch", fetchMock);

    const result = await apiRequest<{ status: string }>("/api/my-profile", {
      method: "PUT",
      body: JSON.stringify({ name: "P03" }),
    });

    expect(result).toEqual({ status: "ok" });
    const [path, options] = fetchMock.mock.calls[0];
    expect(path).toBe("/api/my-profile");
    expect(options.credentials).toBe("include");
    expect(new Headers(options.headers).get("Content-Type")).toBe("application/json");
  });

  // Negative case: a 400 with validation errors throws an ApiError that
  // shows the first validation message to the user.
  it("throws an ApiError with the first validation message on 400", async () => {
    const problem = {
      title: "One or more validation errors occurred.",
      errors: { brightness: ["brightness must be between 0 and 1."] },
    };
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(new Response(JSON.stringify(problem), { status: 400 })),
    );

    const error = await apiRequest("/api/my-profile", { method: "PUT", body: "{}" }).catch(
      (e: unknown) => e,
    );

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(400);
    expect((error as ApiError).message).toBe("brightness must be between 0 and 1.");
  });

  // Negative case: when the backend is down, the user gets a clear message.
  it("throws an ApiError with status 0 when the server can't be reached", async () => {
    vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new TypeError("Failed to fetch")));

    const error = await apiRequest("/health").catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(0);
    expect((error as ApiError).name).toBe("ApiError");
  });

  // A request without a body (GET) doesn't claim to send JSON.
  it("does not add a Content-Type header when there is no body", async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response("{}", { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);

    await apiRequest("/api/my-profile");

    const [, options] = fetchMock.mock.calls[0];
    expect(new Headers(options.headers).has("Content-Type")).toBe(false);
  });

  // A caller-provided Content-Type is kept, not overwritten.
  it("keeps a Content-Type the caller already set", async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response("{}", { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);

    await apiRequest("/api/upload", {
      method: "POST",
      body: "plain text",
      headers: { "Content-Type": "text/plain" },
    });

    const [, options] = fetchMock.mock.calls[0];
    expect(new Headers(options.headers).get("Content-Type")).toBe("text/plain");
  });

  // 204 No Content (e.g. logout) resolves to null instead of failing to parse.
  it("returns null for an empty successful response", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(null, { status: 204 })));

    const result = await apiRequest("/api/auth/logout", { method: "POST" });

    expect(result).toBeNull();
  });

  // A non-JSON success body is returned as plain text.
  it("returns plain text when the body is not JSON", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("hello", { status: 200 })));

    const result = await apiRequest<string>("/text");

    expect(result).toBe("hello");
  });
});

// How server errors are turned into messages people can read.
describe("ApiError messages", () => {
  async function errorFor(body: BodyInit | null, status: number): Promise<ApiError> {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(body, { status })));
    return (await apiRequest("/api/anything").catch((e: unknown) => e)) as ApiError;
  }

  it("uses the problem 'detail' when there are no validation errors", async () => {
    const error = await errorFor(JSON.stringify({ title: "Bad", detail: "Detail text" }), 400);
    expect(error.message).toBe("Detail text");
  });

  it("uses an 'error' field (e.g. pairing claim failures)", async () => {
    const error = await errorFor(
      JSON.stringify({ error: "The code is invalid, expired, or already used." }),
      400,
    );
    expect(error.message).toBe("The code is invalid, expired, or already used.");
    expect(error.payload).toEqual({ error: "The code is invalid, expired, or already used." });
  });

  it("falls back to the problem 'title'", async () => {
    const error = await errorFor(JSON.stringify({ title: "Unauthorized" }), 401);
    expect(error.message).toBe("Unauthorized");
  });

  it("uses a generic message for an object with no known fields", async () => {
    const error = await errorFor(JSON.stringify({ something: 1 }), 418);
    expect(error.message).toBe("The request failed (418).");
  });

  it("shows a short plain-text error body", async () => {
    const error = await errorFor("Server says no", 403);
    expect(error.message).toBe("Server says no");
  });

  it("cuts a long plain-text body to 300 characters", async () => {
    const error = await errorFor("x".repeat(500), 400);
    expect(error.message).toHaveLength(300);
  });

  it("ignores an HTML error page and explains a 400", async () => {
    const error = await errorFor("<html>Bad Request</html>", 400);
    expect(error.message).toBe(
      "The server could not read the request. Check the form and try again.",
    );
  });

  it("explains an empty 401 as a sign-in problem", async () => {
    const error = await errorFor(null, 401);
    expect(error.message).toBe("Email or password did not match. Please try again.");
  });

  it("explains an empty 409 as a sync conflict", async () => {
    const error = await errorFor(null, 409);
    expect(error.message).toBe(
      "This profile changed on the headset. Reload it before saving again.",
    );
  });

  it("explains a 5xx as a service problem", async () => {
    const error = await errorFor(null, 503);
    expect(error.message).toBe("The Halo Vision service had a problem. Please try again.");
  });

  it("uses a generic message for other empty errors", async () => {
    const error = await errorFor(null, 404);
    expect(error.message).toBe("The request failed (404).");
  });
});