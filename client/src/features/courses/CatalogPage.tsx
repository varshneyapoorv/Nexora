import { Search } from "lucide-react";
import { useState } from "react";
import { useSearchParams } from "react-router-dom";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";

import { CourseCard, CourseCardSkeletonGrid } from "./CourseCard";
import { useCourses, useCourseSearch } from "./hooks";

export function CatalogPage() {
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  const page = Math.max(Number(params.get("page")) || 1, 1);
  const [input, setInput] = useState(q);

  const searching = q.trim().length > 0;
  const browse = useCourses(page);
  const search = useCourseSearch(q, page);
  const result = searching ? search : browse;

  function onSubmit(e: React.FormEvent) {
    e.preventDefault();
    const query = input.trim();
    setParams(query ? { q: query } : {});
  }

  function goToPage(p: number) {
    const next = new URLSearchParams(params);
    next.set("page", String(p));
    setParams(next);
  }

  const totalPages = result.data ? Math.ceil(result.data.total / result.data.pageSize) : 0;

  return (
    <div className="mx-auto w-full max-w-6xl px-4 py-10">
      <div className="mb-8 flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
        <h1 className="text-3xl font-bold tracking-tight">
          {searching ? `Results for “${q}”` : "All courses"}
        </h1>
        <form onSubmit={onSubmit} className="flex w-full max-w-sm gap-2" role="search">
          <div className="relative flex-1">
            <Search className="absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
            <Input
              value={input}
              onChange={(e) => setInput(e.target.value)}
              placeholder="Search courses"
              aria-label="Search courses"
              className="pl-9"
            />
          </div>
          <Button type="submit" variant="secondary">Search</Button>
        </form>
      </div>

      <div className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
        {result.isPending ? (
          <CourseCardSkeletonGrid count={8} />
        ) : result.isError ? (
          <p className="col-span-full text-sm text-muted-foreground">
            Couldn't load courses — is the backend running?
          </p>
        ) : result.data.items.length === 0 ? (
          <p className="col-span-full text-sm text-muted-foreground">
            {searching ? "No courses match your search." : "No courses published yet."}
          </p>
        ) : (
          result.data.items.map((c) => <CourseCard key={c.id} course={c} />)
        )}
      </div>

      {totalPages > 1 && (
        <nav className="mt-8 flex items-center justify-center gap-3" aria-label="Pagination">
          <Button variant="outline" size="sm" disabled={page <= 1} onClick={() => goToPage(page - 1)}>
            Previous
          </Button>
          <span className="text-sm text-muted-foreground">
            Page {page} of {totalPages}
          </span>
          <Button variant="outline" size="sm" disabled={page >= totalPages} onClick={() => goToPage(page + 1)}>
            Next
          </Button>
        </nav>
      )}
    </div>
  );
}
