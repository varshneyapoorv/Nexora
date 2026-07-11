import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { Link } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { useAuth } from "@/features/auth/auth-context";
import { ApiError } from "@/lib/api";
import { formatPrice } from "@/lib/utils";

import { chatApi } from "@/features/chat/api";

import { educatorApi } from "./api";
import { EducatorNav } from "./EducatorNav";

export function EducatorCoursesPage() {
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const courses = useQuery({ queryKey: ["educator", "courses"], queryFn: educatorApi.myCourses });
  const [creating, setCreating] = useState(false);

  const pending = user?.educatorStatus === "Pending";

  return (
    <div className="mx-auto w-full max-w-5xl px-4 py-8">
      <EducatorNav />
      <div className="mb-6 flex items-center justify-between gap-3">
        <h1 className="text-2xl font-bold tracking-tight">My courses</h1>
        <div className="flex items-center gap-3">
          <DndToggle />
          <Button onClick={() => setCreating((v) => !v)} disabled={pending}>
            {creating ? "Cancel" : "New course"}
          </Button>
        </div>
      </div>

      {pending && (
        <div className="mb-6 rounded-lg border bg-accent/40 p-4 text-sm">
          Your educator account is <strong>awaiting admin approval</strong>. You can draft courses,
          but publishing unlocks once you're approved.
        </div>
      )}

      {creating && <CreateCourseForm onDone={() => { setCreating(false); queryClient.invalidateQueries({ queryKey: ["educator", "courses"] }); }} />}

      {courses.isPending ? (
        <div className="grid gap-4 sm:grid-cols-2">{Array.from({ length: 2 }, (_, i) => <Skeleton key={i} className="h-28" />)}</div>
      ) : courses.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load your courses.</p>
      ) : courses.data.length === 0 ? (
        <p className="text-muted-foreground">No courses yet — create your first one.</p>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2">
          {courses.data.map((c) => (
            <Card key={c.id}>
              <CardContent className="flex flex-col gap-2 p-4">
                <div className="flex items-start justify-between gap-2">
                  <h2 className="font-semibold leading-snug">{c.title}</h2>
                  <PublishBadge courseId={c.id} lessonCount={c.lessonCount} />
                </div>
                <p className="text-sm text-muted-foreground">
                  {c.lessonCount} lessons · {c.price === 0 ? "Free" : formatPrice(c.price, c.currency)}
                </p>
                <Button variant="outline" size="sm" asChild className="mt-1 self-start">
                  <Link to={`/teach/courses/${c.id}`}>Edit</Link>
                </Button>
              </CardContent>
            </Card>
          ))}
        </div>
      )}
    </div>
  );
}

/** Office-hours / DND toggle (M5): when on, students can't open a new DM to me. */
function DndToggle() {
  const queryClient = useQueryClient();
  const settings = useQuery({ queryKey: ["chat", "settings"], queryFn: chatApi.getSettings });
  const toggle = useMutation({
    mutationFn: (v: boolean) => chatApi.setDnd(v),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["chat", "settings"] }),
  });
  if (settings.isPending) return null;
  return (
    <label className="flex items-center gap-2 text-sm text-muted-foreground">
      <input
        type="checkbox"
        checked={settings.data?.dndEnabled ?? false}
        onChange={(e) => toggle.mutate(e.target.checked)}
      />
      Do not disturb
    </label>
  );
}

function PublishBadge({ courseId, lessonCount }: { courseId: string; lessonCount: number }) {
  // The list DTO doesn't carry IsPublished; the editor is the source of truth.
  // Here we just hint publish-readiness by lesson count.
  return lessonCount > 0
    ? <Badge variant="secondary">{lessonCount} lessons</Badge>
    : <Badge variant="outline">draft</Badge>;
  void courseId;
}

function CreateCourseForm({ onDone }: { onDone: () => void }) {
  const [title, setTitle] = useState("");
  const [price, setPrice] = useState("499");
  const [error, setError] = useState<string | null>(null);

  const create = useMutation({
    mutationFn: () => educatorApi.createCourse({ title, price: Number(price), level: 3 /* AllLevels */ }),
    onSuccess: onDone,
    onError: (e) => setError(e instanceof ApiError ? (e.problem?.title ?? "Failed") : "Failed"),
  });

  return (
    <Card className="mb-6">
      <CardContent className="flex flex-col gap-3 p-4">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="title">Course title</Label>
          <Input id="title" value={title} onChange={(e) => setTitle(e.target.value)} placeholder="e.g. Intro to TypeScript" />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="price">Price (₹)</Label>
          <Input id="price" type="number" min={0} value={price} onChange={(e) => setPrice(e.target.value)} className="max-w-40" />
        </div>
        {error && <p className="text-sm text-destructive">{error}</p>}
        <Button onClick={() => create.mutate()} disabled={create.isPending || title.trim().length < 3} className="self-start">
          {create.isPending ? "Creating…" : "Create draft"}
        </Button>
      </CardContent>
    </Card>
  );
}
