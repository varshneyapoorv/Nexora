import { getAccessToken, setAccessToken } from "./token";

/** Fired when a silent refresh fails — the AuthProvider clears the user. */
export const SESSION_EXPIRED_EVENT = "nexora:session-expired";

/** RFC 7807 problem-details shape the services return. */
export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails | null;

  constructor(status: number, problem: ProblemDetails | null) {
    super(problem?.title ?? `Request failed (${status})`);
    this.name = "ApiError";
    this.status = status;
    this.problem = problem;
  }
}

interface AuthResponseShape {
  accessToken: string;
  expiresInSeconds: number;
  user: unknown;
}

// Single-flight refresh: refresh tokens ROTATE server-side with reuse detection,
// so two concurrent refresh calls would replay the same cookie and revoke the
// whole session family. Every 401 shares one in-flight refresh promise.
let refreshInFlight: Promise<boolean> | null = null;

async function doRefresh(): Promise<boolean> {
  try {
    const res = await fetch("/api/auth/refresh", {
      method: "POST",
      credentials: "same-origin",
    });
    if (!res.ok) return false;
    const body = (await res.json()) as AuthResponseShape;
    setAccessToken(body.accessToken);
    return true;
  } catch {
    return false;
  }
}

// The in-flight promise only guards THIS tab; the refresh cookie is shared by
// the whole browser. Restored/parallel tabs must take turns (Web Locks), or
// the losers replay an already-rotated cookie and reuse detection revokes the
// family. Serialized, each tab refreshes with the latest cookie — which is fine.
function withCrossTabLock(fn: () => Promise<boolean>): Promise<boolean> {
  if (typeof navigator !== "undefined" && navigator.locks) {
    return navigator.locks.request("nexora:refresh", fn);
  }
  return fn();
}

/** Refresh the access token via the HttpOnly cookie; shared across callers. */
export function refreshAccessToken(): Promise<boolean> {
  refreshInFlight ??= withCrossTabLock(doRefresh).finally(() => {
    refreshInFlight = null;
  });
  return refreshInFlight;
}

async function send(path: string, init: RequestInit): Promise<Response> {
  const headers = new Headers(init.headers);
  const token = getAccessToken();
  if (token) headers.set("Authorization", `Bearer ${token}`);
  return fetch(path, { ...init, headers, credentials: "same-origin" });
}

/**
 * Typed JSON client for the gateway (`/api/...`, same-origin via the Vite
 * proxy in dev). On 401 it silently refreshes once and retries; if the
 * refresh fails, the session-expired event tells the AuthProvider to log out.
 */
// 401s on these endpoints mean "bad credentials / no session" — refreshing
// would loop or mask the real error. /api/auth/me deliberately NOT listed:
// an expired-token me() should silently refresh like any other call.
const NO_REFRESH_PATHS = [
  "/api/auth/login",
  "/api/auth/register",
  "/api/auth/refresh",
  "/api/auth/logout",
];

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  if (init.body !== undefined && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  init = { ...init, headers };

  let res = await send(path, init);

  if (res.status === 401 && !NO_REFRESH_PATHS.some((p) => path.startsWith(p))) {
    if (await refreshAccessToken()) {
      res = await send(path, init);
    } else {
      setAccessToken(null);
      window.dispatchEvent(new Event(SESSION_EXPIRED_EVENT));
    }
  }

  if (!res.ok) {
    const problem = (await res.json().catch(() => null)) as ProblemDetails | null;
    throw new ApiError(res.status, problem);
  }
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}
