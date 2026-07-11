// SECURITY.md A3: the access JWT lives ONLY in this module-scope variable —
// never localStorage/sessionStorage/cookies, so XSS can't lift it from storage
// and it vanishes when the tab closes. Sessions survive reloads via the
// HttpOnly refresh cookie (silent refresh), not by persisting this value.

let accessToken: string | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
}
