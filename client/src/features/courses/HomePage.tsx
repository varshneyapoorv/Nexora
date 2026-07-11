import { Search } from "lucide-react";
import { useState } from "react";
import { Link, useNavigate } from "react-router-dom";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";

import { CourseCard, CourseCardSkeletonGrid } from "./CourseCard";
import { useFeaturedCourses } from "./hooks";

export function HomePage() {
  const navigate = useNavigate();
  const [q, setQ] = useState("");
  const featured = useFeaturedCourses();

  function onSearch(e: React.FormEvent) {
    e.preventDefault();
    const query = q.trim();
    navigate(query ? `/courses?q=${encodeURIComponent(query)}` : "/courses");
  }

  return (
    <div className="flex flex-col gap-14 pb-16">
      {/* Hero */}
      <section className="bg-accent/50">
        <div className="mx-auto flex max-w-6xl flex-col items-start gap-5 px-4 py-16 md:py-24">
          <h1 className="max-w-2xl text-4xl font-bold tracking-tight md:text-5xl">
            Learn anything. <span className="text-primary">Teach everything.</span>
          </h1>
          <p className="max-w-xl text-lg text-muted-foreground">
            Courses built by educators who earn what they teach — stream in HLS,
            learn at your pace, chat with your cohort.
          </p>
          <form onSubmit={onSearch} className="flex w-full max-w-lg gap-2" role="search">
            <div className="relative flex-1">
              <Search className="absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
              <Input
                value={q}
                onChange={(e) => setQ(e.target.value)}
                placeholder="What do you want to learn?"
                aria-label="Search courses"
                className="bg-background pl-9"
              />
            </div>
            <Button type="submit">Search</Button>
          </form>
        </div>
      </section>

      {/* Featured */}
      <section className="mx-auto w-full max-w-6xl px-4">
        <div className="mb-5 flex items-center justify-between">
          <h2 className="text-2xl font-semibold tracking-tight">Featured courses</h2>
          <Button variant="link" asChild>
            <Link to="/courses">Browse all →</Link>
          </Button>
        </div>
        <div className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
          {featured.isPending ? (
            <CourseCardSkeletonGrid />
          ) : featured.isError ? (
            <p className="col-span-full text-sm text-muted-foreground">
              Couldn't load courses — is the backend running?
            </p>
          ) : featured.data.length === 0 ? (
            <p className="col-span-full text-sm text-muted-foreground">
              No featured courses yet.
            </p>
          ) : (
            featured.data.map((c) => <CourseCard key={c.id} course={c} />)
          )}
        </div>
      </section>
    </div>
  );
}
