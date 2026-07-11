import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, Upload } from "lucide-react";
import { useState } from "react";
import { Link, useParams } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ApiError } from "@/lib/api";

import { educatorApi } from "./api";
import { useUpload, type UploadPhase } from "./useUpload";

export function CourseEditorPage() {
  const { courseId = "" } = useParams();
  const queryClient = useQueryClient();
  const course = useQuery({
    queryKey: ["educator", "course", courseId],
    queryFn: () => educatorApi.course(courseId),
  });
  const [actionError, setActionError] = useState<string | null>(null);

  const refresh = () => queryClient.invalidateQueries({ queryKey: ["educator", "course", courseId] });

  const publish = useMutation({
    mutationFn: (next: boolean) => (next ? educatorApi.publish(courseId) : educatorApi.unpublish(courseId)),
    onSuccess: () => { setActionError(null); refresh(); },
    onError: (e) => setActionError(e instanceof ApiError ? (e.problem?.title ?? "Failed") : "Failed"),
  });
  const addSection = useMutation({
    mutationFn: (title: string) => educatorApi.addSection(courseId, title, 0),
    onSuccess: refresh,
  });

  if (course.isPending) return <div className="mx-auto max-w-4xl px-4 py-8"><Skeleton className="h-64" /></div>;
  if (course.isError) {
    return (
      <div className="mx-auto max-w-4xl px-4 py-16 text-center">
        <p className="mb-4">Course not found or not yours.</p>
        <Button asChild variant="outline"><Link to="/teach">Back to my courses</Link></Button>
      </div>
    );
  }

  const c = course.data;

  return (
    <div className="mx-auto w-full max-w-4xl px-4 py-8">
      <Link to="/teach" className="text-sm text-muted-foreground hover:underline">← My courses</Link>
      <div className="mt-2 mb-6 flex items-start justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">{c.title}</h1>
          <p className="text-sm text-muted-foreground">
            {c.isPublished ? <Badge>Published</Badge> : <Badge variant="outline">Draft</Badge>} · {c.lessonCount} lessons
          </p>
        </div>
        <Button
          variant={c.isPublished ? "outline" : "default"}
          onClick={() => publish.mutate(!c.isPublished)}
          disabled={publish.isPending}
        >
          {c.isPublished ? "Unpublish" : "Publish"}
        </Button>
      </div>
      {actionError && <p className="mb-4 text-sm text-destructive">{actionError}</p>}

      <section className="mb-6">
        <AddSectionForm onAdd={(t) => addSection.mutate(t)} pending={addSection.isPending} />
      </section>

      <div className="flex flex-col gap-6">
        {c.sections.map((s) => (
          <div key={s.id} className="rounded-lg border">
            <div className="border-b bg-muted/60 px-4 py-2 font-medium">{s.title}</div>
            <ul>
              {s.lessons.map((l) => (
                <li key={l.id} className="flex items-center justify-between gap-2 border-b px-4 py-2 text-sm last:border-b-0">
                  <span className="flex items-center gap-2">
                    {l.title}
                    {l.isPreview && <Badge variant="accent">Preview</Badge>}
                    {l.youTubeVideoId && <Badge variant="secondary">YouTube</Badge>}
                    {l.mediaAssetId && <Badge variant="secondary">HLS</Badge>}
                  </span>
                </li>
              ))}
              {s.lessons.length === 0 && <li className="px-4 py-2 text-sm text-muted-foreground">No lessons yet.</li>}
            </ul>
            <div className="border-t p-3">
              <AddLessonForm sectionId={s.id} onAdded={refresh} />
            </div>
          </div>
        ))}
        {c.sections.length === 0 && <p className="text-sm text-muted-foreground">Add a section to start building the curriculum.</p>}
      </div>
    </div>
  );
}

function AddSectionForm({ onAdd, pending }: { onAdd: (title: string) => void; pending: boolean }) {
  const [title, setTitle] = useState("");
  return (
    <div className="flex gap-2">
      <Input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="New section title" className="max-w-xs" />
      <Button variant="secondary" disabled={pending || title.trim().length === 0} onClick={() => { onAdd(title); setTitle(""); }}>
        Add section
      </Button>
    </div>
  );
}

function AddLessonForm({ sectionId, onAdded }: { sectionId: string; onAdded: () => void }) {
  const [title, setTitle] = useState("");
  const [isPreview, setIsPreview] = useState(false);
  const [youTube, setYouTube] = useState("");
  const [assetId, setAssetId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const { state, upload, reset } = useUpload();

  const add = useMutation({
    mutationFn: () => educatorApi.addLesson(sectionId, {
      title, order: 0, durationSec: 0, isPreview,
      youTubeVideoId: youTube.trim() || undefined,
      mediaAssetId: assetId ?? undefined,
    }),
    onSuccess: () => { setTitle(""); setYouTube(""); setAssetId(null); setIsPreview(false); reset(); setError(null); onAdded(); },
    onError: (e) => setError(e instanceof ApiError ? (e.problem?.title ?? "Failed") : "Failed"),
  });

  async function onFile(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    if (!file) return;
    const id = await upload(file);
    if (id) setAssetId(id);
  }

  const hasSource = youTube.trim().length > 0 || assetId !== null;

  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center gap-2">
        <Input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Lesson title" className="max-w-xs" />
        <label className="flex items-center gap-1.5 text-sm">
          <input type="checkbox" checked={isPreview} onChange={(e) => setIsPreview(e.target.checked)} /> Preview
        </label>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Input value={youTube} onChange={(e) => setYouTube(e.target.value)} placeholder="YouTube video id (or upload →)" className="max-w-xs" disabled={assetId !== null} />
        <Button variant="outline" size="sm" asChild disabled={youTube.trim().length > 0}>
          <label className="cursor-pointer">
            <Upload className="size-4" /> Upload video
            <input type="file" accept="video/*" className="hidden" onChange={onFile} disabled={youTube.trim().length > 0} />
          </label>
        </Button>
        <UploadStatus state={state} />
      </div>
      {error && <p className="text-sm text-destructive">{error}</p>}
      <Button size="sm" className="self-start" disabled={add.isPending || title.trim().length === 0 || !hasSource} onClick={() => add.mutate()}>
        Add lesson
      </Button>
    </div>
  );
}

function UploadStatus({ state }: { state: UploadPhase }) {
  switch (state.phase) {
    case "idle": return null;
    case "requesting":
    case "uploading": return <span className="text-sm text-muted-foreground">Uploading…</span>;
    case "validating": return <span className="text-sm text-muted-foreground">Validating…</span>;
    case "processing": return <span className="text-sm text-muted-foreground">Transcoding… (attach now; it'll be ready shortly)</span>;
    case "ready": return <span className="flex items-center gap-1 text-sm text-primary"><CheckCircle2 className="size-4" /> Ready {state.qualities ? `(${state.qualities})` : ""}</span>;
    case "rejected": return <span className="text-sm text-destructive">Rejected: {state.reason}</span>;
    case "error": return <span className="text-sm text-destructive">{state.message}</span>;
  }
}
