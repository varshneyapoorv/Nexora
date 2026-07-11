import { api } from "@/lib/api";

// Mirrors Nexora.Media.Api StreamGrantResponse + Learning progress DTOs.

export interface StreamGrant {
  type: "youtube" | "hls" | "processing" | "none";
  youTubeVideoId: string | null;
  playlistUrl: string | null;
  expiresInSeconds: number | null;
}

export interface LessonProgress {
  lessonId: string;
  positionSec: number;
  completed: boolean;
  updatedAt: string;
}

export const playerApi = {
  // Also renews the ≤60s path-scoped stream cookie — the server re-runs the FULL
  // authz chain on every call (that's how unenrollment cuts a live session).
  grant: (lessonId: string) => api<StreamGrant>(`/api/media/stream/lesson/${lessonId}`),

  progressForCourse: (courseId: string) =>
    api<LessonProgress[]>(`/api/learning/progress/${courseId}`),

  saveProgress: (courseId: string, lessonId: string, positionSec: number, completed: boolean) =>
    api<void>("/api/learning/progress", {
      method: "PUT",
      body: JSON.stringify({ courseId, lessonId, positionSec: Math.floor(positionSec), completed }),
    }),
};
