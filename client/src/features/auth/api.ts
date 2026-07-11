import { api } from "@/lib/api";

// Mirrors Nexora.Identity.Api AuthDtos (camelCase over the wire).

export interface User {
  id: string;
  email: string;
  displayName: string;
  role: "Student" | "Educator" | "Admin";
  educatorStatus: "Pending" | "Approved" | "Suspended" | null;
}

export interface AuthResponse {
  accessToken: string;
  expiresInSeconds: number;
  user: User;
}

export interface RegisterRequest {
  email: string;
  password: string;
  displayName: string;
  role: "Student" | "Educator";
}

export const authApi = {
  register: (req: RegisterRequest) =>
    api<User>("/api/auth/register", { method: "POST", body: JSON.stringify(req) }),

  login: (email: string, password: string) =>
    api<AuthResponse>("/api/auth/login", {
      method: "POST",
      body: JSON.stringify({ email, password }),
    }),

  logout: () => api<void>("/api/auth/logout", { method: "POST" }),

  me: () => api<User>("/api/auth/me"),
};
