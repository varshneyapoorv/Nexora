import { useQuery } from "@tanstack/react-query";

import { api } from "@/lib/api";

interface EnrollmentStatus {
  enrolled: boolean;
}

/** Is the logged-in user enrolled in this course? Gates the course-page CTA. */
export function useEnrollmentStatus(courseId: string, isAuthenticated: boolean) {
  return useQuery({
    queryKey: ["enrollments", "status", courseId],
    queryFn: () => api<EnrollmentStatus>(`/api/learning/enrollments/me/${courseId}`),
    enabled: isAuthenticated && courseId.length > 0,
    staleTime: 30_000,
  });
}
