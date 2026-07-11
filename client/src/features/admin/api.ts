import { api } from "@/lib/api";

export interface EducatorSummary {
  userId: string;
  email: string;
  displayName: string;
  approvalStatus: "Pending" | "Approved" | "Suspended";
  createdAt: string;
}

export interface AdminUser {
  id: string;
  email: string;
  displayName: string;
  role: "Student" | "Educator" | "Admin";
  educatorStatus: string | null;
  createdAt: string;
}

export interface AdminRevenue {
  currency: string;
  verifiedOrders: number;
  gmv: number;
  platformCommission: number;
  educatorPayouts: number;
  failedTransfers: number;
  refunds: number;
}

export const adminApi = {
  educators: (status?: string) =>
    api<EducatorSummary[]>(`/api/auth/admin/educators${status ? `?status=${status}` : ""}`),
  approve: (userId: string) => api<void>(`/api/auth/admin/educators/${userId}/approve`, { method: "POST" }),
  suspend: (userId: string) => api<void>(`/api/auth/admin/educators/${userId}/suspend`, { method: "POST" }),

  users: (search?: string, role?: string) => {
    const q = new URLSearchParams();
    if (search) q.set("search", search);
    if (role) q.set("role", role);
    const qs = q.toString();
    return api<AdminUser[]>(`/api/auth/admin/users${qs ? `?${qs}` : ""}`);
  },

  revenue: () => api<AdminRevenue>("/api/payments/admin/revenue"),
};
