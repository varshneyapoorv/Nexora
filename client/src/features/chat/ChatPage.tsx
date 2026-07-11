import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Ban, Send } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { Navigate } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { useAuth } from "@/features/auth/auth-context";
import { cn } from "@/lib/utils";

import { chatApi, type ChatMessage, type Conversation } from "./api";
import { ConnectionRequests } from "./ConnectionRequests";
import { useChatHub } from "./useChatHub";

/** /messages — conversation list + thread. Real-time via SignalR, REST fallback. */
export function ChatPage() {
  const { user, status } = useAuth();
  const queryClient = useQueryClient();
  const [activeId, setActiveId] = useState<string | null>(null);
  const [live, setLive] = useState<ChatMessage[]>([]); // messages arriving over the hub

  const conversations = useQuery({
    queryKey: ["chat", "conversations"],
    queryFn: chatApi.conversations,
    enabled: status === "authenticated",
    refetchInterval: 20000,
  });

  const { connected, send: hubSend } = useChatHub((m) => {
    setLive((prev) => (prev.some((x) => x.id === m.id) ? prev : [...prev, m]));
    queryClient.invalidateQueries({ queryKey: ["chat", "conversations"] });
  });

  if (status === "anonymous") return <Navigate to="/login" state={{ from: "/messages" }} replace />;

  return (
    <div className="mx-auto w-full max-w-6xl px-4 py-8">
      <div className="mb-4 flex items-center justify-between">
        <h1 className="text-2xl font-bold tracking-tight">Messages</h1>
        <span className={cn("text-xs", connected ? "text-primary" : "text-muted-foreground")}>
          {connected ? "● live" : "○ offline"}
        </span>
      </div>

      <ConnectionRequests />

      <div className="grid gap-4 md:grid-cols-[300px_1fr]">
        {/* Conversation list */}
        <aside className="rounded-lg border">
          {conversations.isPending ? (
            <div className="p-3"><Skeleton className="h-40" /></div>
          ) : (conversations.data ?? []).length === 0 ? (
            <p className="p-4 text-sm text-muted-foreground">
              No conversations yet. Message a course's educator from its page, or connect with a classmate.
            </p>
          ) : (
            <ul>
              {(conversations.data ?? []).map((c) => (
                <li key={c.id}>
                  <button
                    type="button"
                    onClick={() => { setActiveId(c.id); setLive([]); }}
                    className={cn(
                      "flex w-full flex-col gap-0.5 border-b px-3 py-2.5 text-left text-sm last:border-b-0",
                      activeId === c.id ? "bg-accent" : "hover:bg-muted/50",
                    )}
                  >
                    <span className="flex items-center justify-between gap-2">
                      <span className="font-medium">{c.type === "StudentEducator" ? "Educator" : "Classmate"}</span>
                      {c.muted && <Badge variant="outline">muted</Badge>}
                    </span>
                    <span className="truncate text-muted-foreground">{c.lastMessage ?? "No messages yet"}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </aside>

        {/* Thread */}
        {activeId && user ? (
          <Thread
            key={activeId}
            conversation={(conversations.data ?? []).find((c) => c.id === activeId)!}
            meId={user.id}
            live={live}
            hubSend={hubSend}
          />
        ) : (
          <div className="flex items-center justify-center rounded-lg border text-muted-foreground">
            Select a conversation
          </div>
        )}
      </div>
    </div>
  );
}

function Thread({ conversation, meId, live, hubSend }: {
  conversation: Conversation;
  meId: string;
  live: ChatMessage[];
  hubSend: (id: string, body: string) => Promise<boolean>;
}) {
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState("");
  const [error, setError] = useState<string | null>(null);
  const endRef = useRef<HTMLDivElement>(null);

  const history = useQuery({
    queryKey: ["chat", "messages", conversation.id],
    queryFn: () => chatApi.messages(conversation.id),
  });

  // Merge history + live (dedup) in time order.
  const all = [...(history.data ?? []), ...live.filter((m) => m.conversationId === conversation.id)]
    .filter((m, i, arr) => arr.findIndex((x) => x.id === m.id) === i)
    .sort((a, b) => a.sentAt.localeCompare(b.sentAt));

  useEffect(() => { endRef.current?.scrollIntoView({ behavior: "smooth" }); }, [all.length]);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const body = draft.trim();
    if (!body) return;
    setDraft("");
    setError(null);
    try {
      // Prefer the live hub; fall back to REST if not connected.
      const sent = await hubSend(conversation.id, body);
      if (!sent) {
        await chatApi.send(conversation.id, body);
        queryClient.invalidateQueries({ queryKey: ["chat", "messages", conversation.id] });
      }
    } catch {
      setError("Couldn't send — you may no longer have access to this conversation.");
    }
  }

  const block = useMutation({
    mutationFn: () => chatApi.block(conversation.otherUserId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["chat"] }),
  });

  return (
    <div className="flex h-128 flex-col rounded-lg border">
      <div className="flex items-center justify-between border-b px-4 py-2">
        <span className="text-sm font-medium">
          {conversation.type === "StudentEducator" ? "Educator" : "Classmate"}
        </span>
        <Button variant="ghost" size="sm" onClick={() => block.mutate()} title="Block">
          <Ban className="size-4" /> Block
        </Button>
      </div>

      <div className="flex-1 overflow-y-auto p-4">
        {history.isPending ? (
          <Skeleton className="h-24" />
        ) : all.length === 0 ? (
          <p className="text-sm text-muted-foreground">No messages yet — say hello.</p>
        ) : (
          <ul className="flex flex-col gap-2">
            {all.map((m) => (
              <li key={m.id} className={cn("flex", m.senderId === meId ? "justify-end" : "justify-start")}>
                <span className={cn(
                  "max-w-[75%] rounded-lg px-3 py-1.5 text-sm",
                  m.senderId === meId ? "bg-primary text-primary-foreground" : "bg-muted",
                )}>
                  {m.body}
                </span>
              </li>
            ))}
          </ul>
        )}
        <div ref={endRef} />
      </div>

      <form onSubmit={submit} className="flex gap-2 border-t p-3">
        <Input value={draft} onChange={(e) => setDraft(e.target.value)} placeholder="Type a message" aria-label="Message" />
        <Button type="submit" disabled={draft.trim().length === 0}><Send className="size-4" /></Button>
      </form>
      {error && <p className="px-3 pb-2 text-xs text-destructive">{error}</p>}
    </div>
  );
}
