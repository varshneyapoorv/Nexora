import { BookOpen, CheckCircle2, Clock, PlayCircle } from "lucide-react";
import { Link, useLocation, useParams } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { useAuth } from "@/features/auth/auth-context";
import { useEnrollmentStatus } from "@/features/checkout/hooks";
import { useCheckout } from "@/features/checkout/useCheckout";
import { ApiError } from "@/lib/api";
import { formatDuration, formatPrice } from "@/lib/utils";

import type { CourseDetail } from "./types";
import { useCourseDetail } from "./hooks";

/** The purchase CTA: login gate → Razorpay checkout → enrolled state.
 * The server owns every money decision; this only drives the modal. */
function EnrollAction({ course }: { course: CourseDetail }) {
  const { user, status } = useAuth();
  const location = useLocation();
  const enrollment = useEnrollmentStatus(course.id, status === "authenticated");
  const { state, startCheckout } = useCheckout(course.id, user);

  if (status === "restoring" || enrollment.isLoading) {
    return <Skeleton className="h-10 w-full" />;
  }

  const hasPreviews = course.sections.some((s) => s.lessons.some((l) => l.isPreview));

  if (!user) {
    return (
      <>
        <Button size="lg" asChild>
          <Link to="/login" state={{ from: location.pathname }}>
            Log in to enroll
          </Link>
        </Button>
        {hasPreviews && (
          <Button variant="outline" asChild>
            <Link to={`/learn/${course.id}`}>Watch free previews</Link>
          </Button>
        )}
      </>
    );
  }

  if (enrollment.data?.enrolled || state.phase === "enrolled") {
    return (
      <div className="flex flex-col gap-2">
        <div className="flex items-center justify-center gap-2 rounded-md bg-accent px-3 py-2.5 font-medium text-accent-foreground">
          <CheckCircle2 className="size-5" aria-hidden /> You're enrolled
        </div>
        <Button size="lg" asChild>
          <Link to={`/learn/${course.id}`}>Start learning</Link>
        </Button>
      </div>
    );
  }

  if (course.price === 0) {
    return (
      <Button size="lg" disabled title="Free enrollment arrives with the player (M6)">
        Free — coming soon
      </Button>
    );
  }

  const busy = state.phase === "creating-order" || state.phase === "paying" || state.phase === "verifying";
  return (
    <>
      <Button size="lg" onClick={startCheckout} disabled={busy}>
        {state.phase === "creating-order"
          ? "Preparing checkout…"
          : state.phase === "paying"
            ? "Complete payment…"
            : state.phase === "verifying"
              ? "Verifying payment…"
              : `Enroll for ${formatPrice(course.price, course.currency)}`}
      </Button>
      {state.phase === "error" && (
        <p className="text-center text-sm text-destructive">{state.message}</p>
      )}
      {hasPreviews && (
        <Button variant="outline" asChild>
          <Link to={`/learn/${course.id}`}>Watch free previews</Link>
        </Button>
      )}
      <p className="text-center text-xs text-muted-foreground">
        Secure payment via Razorpay. 50% goes directly to the educator.
      </p>
    </>
  );
}

export function CoursePage() {
  const { slug = "" } = useParams();
  const course = useCourseDetail(slug);

  if (course.isPending) {
    return (
      <div className="mx-auto w-full max-w-6xl px-4 py-10">
        <Skeleton className="mb-4 h-10 w-2/3" />
        <Skeleton className="mb-8 h-5 w-1/2" />
        <div className="grid gap-8 lg:grid-cols-[1fr_340px]">
          <div className="flex flex-col gap-3">
            {Array.from({ length: 4 }, (_, i) => (
              <Skeleton key={i} className="h-14 w-full" />
            ))}
          </div>
          <Skeleton className="h-72 w-full" />
        </div>
      </div>
    );
  }

  if (course.isError) {
    const notFound = course.error instanceof ApiError && course.error.status === 404;
    return (
      <div className="mx-auto flex w-full max-w-2xl flex-col items-center gap-4 px-4 py-24 text-center">
        <h1 className="text-2xl font-semibold">
          {notFound ? "Course not found" : "Couldn't load this course"}
        </h1>
        <p className="text-muted-foreground">
          {notFound
            ? "It may have been unpublished or the link is wrong."
            : "Please try again in a moment."}
        </p>
        <Button asChild variant="outline">
          <Link to="/courses">Browse courses</Link>
        </Button>
      </div>
    );
  }

  const c = course.data;
  const totalSec = c.sections.flatMap((s) => s.lessons).reduce((acc, l) => acc + l.durationSec, 0);

  return (
    <div>
      {/* Title band */}
      <section className="bg-accent/50">
        <div className="mx-auto flex max-w-6xl flex-col gap-3 px-4 py-10">
          <h1 className="max-w-3xl text-3xl font-bold tracking-tight md:text-4xl">{c.title}</h1>
          {c.subtitle && <p className="max-w-3xl text-lg text-muted-foreground">{c.subtitle}</p>}
          <div className="flex flex-wrap items-center gap-3 text-sm">
            <span>
              By <span className="font-medium">{c.educatorDisplayName}</span>
            </span>
            <Badge variant="secondary">{c.level === "AllLevels" ? "All levels" : c.level}</Badge>
            <span className="flex items-center gap-1 text-muted-foreground">
              <BookOpen className="size-4" aria-hidden /> {c.lessonCount} lessons
            </span>
            {totalSec > 0 && (
              <span className="flex items-center gap-1 text-muted-foreground">
                <Clock className="size-4" aria-hidden /> {Math.round(totalSec / 60)} min total
              </span>
            )}
          </div>
        </div>
      </section>

      <div className="mx-auto grid w-full max-w-6xl gap-8 px-4 py-10 lg:grid-cols-[1fr_340px]">
        {/* Description + curriculum */}
        <div className="flex flex-col gap-10">
          {c.description && (
            <section>
              <h2 className="mb-3 text-xl font-semibold">About this course</h2>
              <p className="whitespace-pre-line leading-relaxed text-muted-foreground">
                {c.description}
              </p>
            </section>
          )}

          <section>
            <h2 className="mb-3 text-xl font-semibold">Course content</h2>
            <div className="flex flex-col gap-4">
              {c.sections.map((section) => (
                <div key={section.id} className="overflow-hidden rounded-lg border">
                  <div className="border-b bg-muted/60 px-4 py-2.5 font-medium">
                    {section.title}
                  </div>
                  <ul>
                    {section.lessons.map((lesson) => (
                      <li
                        key={lesson.id}
                        className="flex items-center justify-between gap-3 border-b px-4 py-2.5 text-sm last:border-b-0"
                      >
                        <span className="flex min-w-0 items-center gap-2">
                          <PlayCircle className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                          <span className="truncate">{lesson.title}</span>
                          {lesson.isPreview && <Badge variant="accent">Preview</Badge>}
                        </span>
                        <span className="shrink-0 text-muted-foreground">
                          {formatDuration(lesson.durationSec)}
                        </span>
                      </li>
                    ))}
                  </ul>
                </div>
              ))}
              {c.sections.length === 0 && (
                <p className="text-sm text-muted-foreground">Curriculum coming soon.</p>
              )}
            </div>
          </section>
        </div>

        {/* Purchase card */}
        <aside>
          <Card className="sticky top-20 overflow-hidden">
            <div className="flex aspect-video items-center justify-center bg-accent">
              {c.thumbnailUrl ? (
                <img src={c.thumbnailUrl} alt="" className="h-full w-full object-cover" />
              ) : (
                <BookOpen className="size-12 text-accent-foreground/40" aria-hidden />
              )}
            </div>
            <CardContent className="flex flex-col gap-4 p-5">
              <span className="text-3xl font-bold">
                {c.price === 0 ? "Free" : formatPrice(c.price, c.currency)}
              </span>
              <EnrollAction course={c} />
            </CardContent>
          </Card>
        </aside>
      </div>
    </div>
  );
}
