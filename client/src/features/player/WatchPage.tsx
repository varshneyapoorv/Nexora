import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, Lock, MessageCircle, PlayCircle } from "lucide-react";
import { useEffect, useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { useAuth } from "@/features/auth/auth-context";
import { chatApi } from "@/features/chat/api";
import { useEnrollmentStatus } from "@/features/checkout/hooks";
import type { CourseDetail, Lesson } from "@/features/courses/types";
import { ApiError, api } from "@/lib/api";
import { cn, formatDuration } from "@/lib/utils";

import { playerApi } from "./api";
import { LessonPlayer } from "./LessonPlayer";

/** Enrolled-only: opens (or reuses) the direct thread with the course's educator. */
function MessageEducatorButton({ courseId }: { courseId: string }) {
  const navigate = useNavigate();
  const [note, setNote] = useState<string | null>(null);
  const open = useMutation({
    mutationFn: () => chatApi.openEducator(courseId),
    onSuccess: () => navigate("/messages"),
    onError: (e) => setNote(e instanceof ApiError ? (e.problem?.title ?? "Couldn't open chat.") : "Couldn't open chat."),
  });
  return (
    <div className="flex flex-col items-end gap-1">
      <Button variant="outline" size="sm" onClick={() => open.mutate()} disabled={open.isPending}>
        <MessageCircle className="size-4" /> Message educator
      </Button>
      {note && <span className="text-xs text-muted-foreground">{note}</span>}
    </div>
  );
}

function useCourseById(courseId: string) {
  return useQuery({
    queryKey: ["courses", "detail-by-id", courseId],
    queryFn: () => api<CourseDetail>(`/api/catalog/courses/by-id/${courseId}`),
    enabled: courseId.length > 0,
  });
}

/** /learn/:courseId — curriculum sidebar + player + resume/progress. */
export function WatchPage() {
  const { courseId = "" } = useParams();
  const { status } = useAuth();
  const queryClient = useQueryClient();

  const course = useCourseById(courseId);
  const enrollment = useEnrollmentStatus(courseId, status === "authenticated");
  const enrolled = enrollment.data?.enrolled ?? false;

  const progress = useQuery({
    queryKey: ["progress", courseId],
    queryFn: () => playerApi.progressForCourse(courseId),
    enabled: enrolled,
  });

  const saveProgress = useMutation({
    mutationFn: ({ lessonId, positionSec, completed }: { lessonId: string; positionSec: number; completed: boolean }) =>
      playerApi.saveProgress(courseId, lessonId, positionSec, completed),
    onSuccess: (_, { completed }) => {
      if (completed) queryClient.invalidateQueries({ queryKey: ["progress", courseId] });
    },
  });

  const [selectedId, setSelectedId] = useState<string | null>(null);

  const lessons: Lesson[] = course.data?.sections.flatMap((s) => s.lessons) ?? [];
  const selected = lessons.find((l) => l.id === selectedId) ?? null;

  // Default selection: first unfinished lesson (resume), else first lesson.
  useEffect(() => {
    if (selectedId || lessons.length === 0 || (enrolled && progress.isPending)) return;
    const done = new Set((progress.data ?? []).filter((p) => p.completed).map((p) => p.lessonId));
    const next = lessons.find((l) => !done.has(l.id)) ?? lessons[0];
    setSelectedId(next.id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [lessons.length, progress.data, enrolled]);

  if (course.isPending) {
    return (
      <div className="mx-auto grid w-full max-w-6xl gap-6 px-4 py-8 lg:grid-cols-[1fr_320px]">
        <Skeleton className="aspect-video w-full" />
        <Skeleton className="h-96 w-full" />
      </div>
    );
  }
  if (course.isError) {
    return (
      <div className="mx-auto flex max-w-xl flex-col items-center gap-4 px-4 py-24 text-center">
        <h1 className="text-2xl font-semibold">Course not found</h1>
        <Button asChild variant="outline"><Link to="/my-courses">My courses</Link></Button>
      </div>
    );
  }

  const c = course.data;
  const resumeFor = (lessonId: string) =>
    progress.data?.find((p) => p.lessonId === lessonId)?.positionSec ?? 0;
  const completedSet = new Set((progress.data ?? []).filter((p) => p.completed).map((p) => p.lessonId));

  return (
    <div className="mx-auto grid w-full max-w-6xl gap-6 px-4 py-8 lg:grid-cols-[1fr_320px]">
      <div className="flex min-w-0 flex-col gap-4">
        {selected ? (
          <>
            <LessonPlayer
              key={selected.id}
              lessonId={selected.id}
              startAtSec={resumeFor(selected.id)}
              onProgress={
                enrolled
                  ? (positionSec, ended) =>
                      saveProgress.mutate({ lessonId: selected.id, positionSec, completed: ended })
                  : undefined
              }
            />
            <div className="flex items-start justify-between gap-3">
              <div>
                <h1 className="text-xl font-semibold">{selected.title}</h1>
                <p className="text-sm text-muted-foreground">{c.title} · {c.educatorDisplayName}</p>
              </div>
              {enrolled && <MessageEducatorButton courseId={courseId} />}
            </div>
          </>
        ) : (
          <div className="flex aspect-video items-center justify-center rounded-lg bg-muted text-muted-foreground">
            Select a lesson
          </div>
        )}
        {!enrolled && status !== "restoring" && (
          <div className="rounded-lg border bg-accent/40 p-4 text-sm">
            You're watching free previews.{" "}
            <Link to={`/courses/${c.slug}`} className="font-medium text-primary underline-offset-4 hover:underline">
              Enroll to unlock the full course →
            </Link>
          </div>
        )}
      </div>

      {/* Curriculum sidebar */}
      <aside className="flex flex-col gap-3">
        {c.sections.map((section) => (
          <div key={section.id} className="overflow-hidden rounded-lg border">
            <div className="border-b bg-muted/60 px-3 py-2 text-sm font-medium">{section.title}</div>
            <ul>
              {section.lessons.map((lesson) => {
                const locked = !enrolled && !lesson.isPreview;
                return (
                  <li key={lesson.id}>
                    <button
                      type="button"
                      disabled={locked}
                      onClick={() => setSelectedId(lesson.id)}
                      className={cn(
                        "flex w-full items-center justify-between gap-2 border-b px-3 py-2 text-left text-sm last:border-b-0",
                        lesson.id === selectedId ? "bg-accent" : "hover:bg-muted/50",
                        locked && "cursor-not-allowed opacity-50",
                      )}
                    >
                      <span className="flex min-w-0 items-center gap-2">
                        {completedSet.has(lesson.id) ? (
                          <CheckCircle2 className="size-4 shrink-0 text-primary" aria-hidden />
                        ) : locked ? (
                          <Lock className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                        ) : (
                          <PlayCircle className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                        )}
                        <span className="truncate">{lesson.title}</span>
                        {lesson.isPreview && !enrolled && <Badge variant="accent">Preview</Badge>}
                      </span>
                      <span className="shrink-0 text-xs text-muted-foreground">
                        {formatDuration(lesson.durationSec)}
                      </span>
                    </button>
                  </li>
                );
              })}
            </ul>
          </div>
        ))}
      </aside>
    </div>
  );
}
