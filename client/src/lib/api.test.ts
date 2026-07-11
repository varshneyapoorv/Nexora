import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { api, ApiError, refreshAccessToken, SESSION_EXPIRED_EVENT } from "./api";
import { getAccessToken, setAccessToken } from "./token";

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.stubGlobal("fetch", fetchMock);
  setAccessToken(null);
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("api client — silent refresh on 401 (SECURITY.md A3/A4)", () => {
  it("attaches the in-memory access token as a Bearer header", async () => {
    setAccessToken("token-1");
    fetchMock.mockResolvedValueOnce(jsonResponse(200, { ok: true }));

    await api("/api/catalog/courses");

    const [, init] = fetchMock.mock.calls[0]!;
    expect(new Headers(init?.headers).get("Authorization")).toBe("Bearer token-1");
  });

  it("on 401: refreshes once, stores the new token, retries the request", async () => {
    setAccessToken("stale");
    fetchMock
      .mockResolvedValueOnce(jsonResponse(401, { title: "expired" })) // original
      .mockResolvedValueOnce(
        jsonResponse(200, { accessToken: "fresh", expiresInSeconds: 900, user: {} }),
      ) // refresh
      .mockResolvedValueOnce(jsonResponse(200, { data: 42 })); // retry

    const result = await api<{ data: number }>("/api/learning/progress");

    expect(result.data).toBe(42);
    expect(getAccessToken()).toBe("fresh");
    expect(fetchMock.mock.calls[1]![0]).toBe("/api/auth/refresh");
    const retryHeaders = new Headers(fetchMock.mock.calls[2]![1]?.headers);
    expect(retryHeaders.get("Authorization")).toBe("Bearer fresh");
  });

  it("failed refresh clears the token and fires the session-expired event", async () => {
    setAccessToken("stale");
    const expired = vi.fn();
    window.addEventListener(SESSION_EXPIRED_EVENT, expired);
    fetchMock
      .mockResolvedValueOnce(jsonResponse(401, { title: "expired" }))
      .mockResolvedValueOnce(jsonResponse(401, { title: "Session revoked." }));

    await expect(api("/api/learning/progress")).rejects.toBeInstanceOf(ApiError);

    expect(getAccessToken()).toBeNull();
    expect(expired).toHaveBeenCalledOnce();
    window.removeEventListener(SESSION_EXPIRED_EVENT, expired);
  });

  it("does NOT try to refresh for /api/auth/* requests (avoids loops)", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(401, { title: "Invalid credentials." }));

    await expect(
      api("/api/auth/login", { method: "POST", body: "{}" }),
    ).rejects.toBeInstanceOf(ApiError);

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("concurrent refreshes are single-flight (rotation reuse-detection safety)", async () => {
    let resolveRefresh!: (r: Response) => void;
    fetchMock.mockReturnValue(
      new Promise<Response>((resolve) => {
        resolveRefresh = resolve;
      }),
    );

    const a = refreshAccessToken();
    const b = refreshAccessToken();
    resolveRefresh(
      jsonResponse(200, { accessToken: "only-once", expiresInSeconds: 900, user: {} }),
    );

    expect(await a).toBe(true);
    expect(await b).toBe(true);
    // Two callers, ONE network call — a second call would replay the rotated
    // cookie and trigger server-side reuse detection (family revocation).
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(getAccessToken()).toBe("only-once");
  });

  it("refresh runs under the cross-tab Web Lock when the API exists (multi-tab safety)", async () => {
    const request = vi.fn((_name: string, cb: () => Promise<boolean>) => cb());
    vi.stubGlobal("navigator", { locks: { request } });
    fetchMock.mockResolvedValueOnce(
      jsonResponse(200, { accessToken: "locked", expiresInSeconds: 900, user: {} }),
    );

    expect(await refreshAccessToken()).toBe(true);

    // Another tab refreshing at the same instant would queue on this named
    // lock instead of replaying a rotated cookie into reuse detection.
    expect(request).toHaveBeenCalledWith("nexora:refresh", expect.any(Function));
    expect(getAccessToken()).toBe("locked");
  });

  it("wraps problem-details errors in ApiError", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(404, { title: "Not Found", status: 404 }));

    const err: ApiError = await api("/api/catalog/courses/nope").then(
      () => {
        throw new Error("expected the request to fail");
      },
      (e: ApiError) => e,
    );

    expect(err).toBeInstanceOf(ApiError);
    expect(err.status).toBe(404);
    expect(err.problem?.title).toBe("Not Found");
  });
});
