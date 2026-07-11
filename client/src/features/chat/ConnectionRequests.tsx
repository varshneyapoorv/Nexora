import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { Button } from "@/components/ui/button";
import { useAuth } from "@/features/auth/auth-context";

import { chatApi } from "./api";

/** Incoming student↔student connection requests to accept/reject. Outgoing pending
 * ones are shown as "sent". Kept compact — appears above the conversation list. */
export function ConnectionRequests() {
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const connections = useQuery({ queryKey: ["chat", "connections"], queryFn: chatApi.connections });

  const respond = useMutation({
    mutationFn: async ({ id, accept }: { id: string; accept: boolean }) => {
      if (accept) await chatApi.accept(id);
      else await chatApi.reject(id);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["chat", "connections"] });
      queryClient.invalidateQueries({ queryKey: ["chat", "conversations"] });
    },
  });

  const incoming = connections.data?.filter((c) => c.toUserId === user?.id) ?? [];
  const outgoing = connections.data?.filter((c) => c.fromUserId === user?.id) ?? [];
  if (incoming.length === 0 && outgoing.length === 0) return null;

  return (
    <div className="mb-4 rounded-lg border bg-accent/30 p-3">
      {incoming.length > 0 && (
        <>
          <p className="mb-2 text-sm font-medium">Connection requests</p>
          <ul className="flex flex-col gap-2">
            {incoming.map((c) => (
              <li key={c.id} className="flex items-center justify-between gap-2 text-sm">
                <span>A classmate wants to connect.</span>
                <span className="flex gap-2">
                  <Button size="sm" disabled={respond.isPending} onClick={() => respond.mutate({ id: c.id, accept: true })}>Accept</Button>
                  <Button size="sm" variant="outline" disabled={respond.isPending} onClick={() => respond.mutate({ id: c.id, accept: false })}>Decline</Button>
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
      {outgoing.length > 0 && (
        <p className="mt-2 text-xs text-muted-foreground">{outgoing.length} request(s) sent, awaiting response.</p>
      )}
    </div>
  );
}
