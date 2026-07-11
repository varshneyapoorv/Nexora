import { api } from "@/lib/api";
import type { CourseDetail } from "@/features/courses/types";

// ── Earnings (Payments /api/payments/educator/dashboard) ─────────────────────
export interface CourseEarningLine {
  courseId: string;
  courseTitle: string;
  students: number;
  gross: number;
}
export interface EducatorDashboard {
  currency: string;
  totalStudents: number;   // distinct buyers
  totalEnrolments: number; // sales (a buyer in 2 courses counts twice)
  grossEarned: number;
  pendingPayout: number;
  settledPayout: number;
  failedTransfers: number;
  courses: CourseEarningLine[];
}

// ── Authoring (Catalog /api/catalog/educator) ────────────────────────────────
export interface CourseCard {
  id: string;
  slug: string;
  title: string;
  subtitle: string | null;
  price: number;
  currency: string;
  level: string;
  isFeatured: boolean;
  lessonCount: number;
}
export interface CreateCourse {
  title: string;
  subtitle?: string;
  description?: string;
  thumbnailUrl?: string;
  trailerUrl?: string;
  price: number;
  currency?: string;
  level: number; // CourseLevel enum ordinal
}
export interface CreateLesson {
  title: string;
  order: number;
  durationSec: number;
  isPreview: boolean;
  youTubeVideoId?: string;
  mediaAssetId?: string;
}

// ── Media upload (Media /api/media/uploads) ──────────────────────────────────
export interface CreateUploadResponse {
  assetId: string;
  uploadUrl: string;
  expiresAt: string;
}
export interface AssetStatusResponse {
  assetId: string;
  status: "AwaitingUpload" | "Quarantined" | "Validated" | "Ready" | "Rejected" | "TranscodeFailed";
  rejectReason: string | null;
  qualities: string | null;
}

export const educatorApi = {
  dashboard: () => api<EducatorDashboard>("/api/payments/educator/dashboard"),

  myCourses: () => api<CourseCard[]>("/api/catalog/educator/courses"),
  course: (id: string) => api<CourseDetail>(`/api/catalog/educator/courses/${id}`),
  createCourse: (body: CreateCourse) =>
    api<CourseDetail>("/api/catalog/educator/courses", { method: "POST", body: JSON.stringify(body) }),
  updateCourse: (id: string, body: CreateCourse) =>
    api<void>(`/api/catalog/educator/courses/${id}`, { method: "PUT", body: JSON.stringify(body) }),
  publish: (id: string) => api<void>(`/api/catalog/educator/courses/${id}/publish`, { method: "POST" }),
  unpublish: (id: string) => api<void>(`/api/catalog/educator/courses/${id}/unpublish`, { method: "POST" }),
  addSection: (courseId: string, title: string, order: number) =>
    api<{ id: string }>(`/api/catalog/educator/courses/${courseId}/sections`, {
      method: "POST",
      body: JSON.stringify({ title, order }),
    }),
  addLesson: (sectionId: string, body: CreateLesson) =>
    api<{ id: string }>(`/api/catalog/educator/sections/${sectionId}/lessons`, {
      method: "POST",
      body: JSON.stringify(body),
    }),

  // Upload: create (presigned PUT) → PUT bytes straight to storage → complete → poll.
  createUpload: (fileName: string, contentType: string, sizeBytes: number) =>
    api<CreateUploadResponse>("/api/media/uploads", {
      method: "POST",
      body: JSON.stringify({ fileName, contentType, sizeBytes }),
    }),
  completeUpload: (assetId: string) =>
    api<AssetStatusResponse>(`/api/media/uploads/${assetId}/complete`, { method: "POST" }),
  assetStatus: (assetId: string) => api<AssetStatusResponse>(`/api/media/uploads/${assetId}`),
};
