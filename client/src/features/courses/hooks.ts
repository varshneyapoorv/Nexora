import { keepPreviousData, useQuery } from "@tanstack/react-query";

import { coursesApi } from "./api";

export function useCourses(page: number) {
  return useQuery({
    queryKey: ["courses", "list", page],
    queryFn: () => coursesApi.list(page),
    placeholderData: keepPreviousData,
  });
}

export function useFeaturedCourses() {
  return useQuery({
    queryKey: ["courses", "featured"],
    queryFn: coursesApi.featured,
  });
}

export function useCourseSearch(q: string, page: number) {
  return useQuery({
    queryKey: ["courses", "search", q, page],
    queryFn: () => coursesApi.search(q, page),
    enabled: q.trim().length > 0,
    placeholderData: keepPreviousData,
  });
}

export function useCourseDetail(slug: string) {
  return useQuery({
    queryKey: ["courses", "detail", slug],
    queryFn: () => coursesApi.detail(slug),
  });
}
