import { api } from "@/lib/api";

import type { CourseCard, CourseDetail, Paged } from "./types";

export const coursesApi = {
  list: (page = 1, pageSize = 20) =>
    api<Paged<CourseCard>>(`/api/catalog/courses?page=${page}&pageSize=${pageSize}`),

  featured: () => api<CourseCard[]>("/api/catalog/courses/featured"),

  search: (q: string, page = 1, pageSize = 20) =>
    api<Paged<CourseCard>>(
      `/api/catalog/courses/search?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`,
    ),

  detail: (slug: string) =>
    api<CourseDetail>(`/api/catalog/courses/${encodeURIComponent(slug)}`),
};
