import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";

import { adminApi, type EducatorSummary } from "./api";
import { AdminNav } from "./AdminNav";

export function AdminEducatorsPage() {
  const queryClient = useQueryClient();
  const educators = useQuery({ queryKey: ["admin", "educators"], queryFn: () => adminApi.educators() });

  const act = useMutation({
    mutationFn: ({ userId, action }: { userId: string; action: "approve" | "suspend" }) =>
      action === "approve" ? adminApi.approve(userId) : adminApi.suspend(userId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["admin", "educators"] }),
  });

  const pending = educators.data?.filter((e) => e.approvalStatus === "Pending") ?? [];
  const others = educators.data?.filter((e) => e.approvalStatus !== "Pending") ?? [];

  return (
    <div className="mx-auto w-full max-w-5xl px-4 py-8">
      <AdminNav />
      <h1 className="mb-6 text-2xl font-bold tracking-tight">Educators</h1>

      {educators.isPending ? (
        <Skeleton className="h-40" />
      ) : educators.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load educators.</p>
      ) : (
        <>
          <h2 className="mb-2 text-sm font-semibold uppercase tracking-wide text-muted-foreground">
            Awaiting approval ({pending.length})
          </h2>
          {pending.length === 0 ? (
            <p className="mb-6 text-sm text-muted-foreground">Nothing in the queue.</p>
          ) : (
            <div className="mb-8 overflow-hidden rounded-lg border">
              {pending.map((e) => <Row key={e.userId} e={e} onAct={act.mutate} busy={act.isPending} />)}
            </div>
          )}

          <h2 className="mb-2 text-sm font-semibold uppercase tracking-wide text-muted-foreground">All educators</h2>
          <div className="overflow-hidden rounded-lg border">
            {others.map((e) => <Row key={e.userId} e={e} onAct={act.mutate} busy={act.isPending} />)}
            {others.length === 0 && <p className="px-4 py-3 text-sm text-muted-foreground">None yet.</p>}
          </div>
        </>
      )}
    </div>
  );
}

function Row({ e, onAct, busy }: {
  e: EducatorSummary;
  onAct: (v: { userId: string; action: "approve" | "suspend" }) => void;
  busy: boolean;
}) {
  const variant = e.approvalStatus === "Approved" ? "default" : e.approvalStatus === "Suspended" ? "destructive" : "secondary";
  return (
    <div className="flex items-center justify-between gap-3 border-b px-4 py-3 text-sm last:border-b-0">
      <div className="min-w-0">
        <p className="font-medium">{e.displayName}</p>
        <p className="truncate text-muted-foreground">{e.email}</p>
      </div>
      <div className="flex items-center gap-2">
        <Badge variant={variant}>{e.approvalStatus}</Badge>
        {e.approvalStatus !== "Approved" && (
          <Button size="sm" disabled={busy} onClick={() => onAct({ userId: e.userId, action: "approve" })}>Approve</Button>
        )}
        {e.approvalStatus !== "Suspended" && (
          <Button size="sm" variant="outline" disabled={busy} onClick={() => onAct({ userId: e.userId, action: "suspend" })}>Suspend</Button>
        )}
      </div>
    </div>
  );
}
