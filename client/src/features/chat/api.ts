import { api } from "@/lib/api";

export interface Conversation {
  id: string;
  type: "StudentStudent" | "StudentEducator";
  courseId: string;
  otherUserId: string;
  lastMessage: string | null;
  lastAt: string | null;
  archived: boolean;
  muted: boolean;
}
export interface ChatMessage {
  id: string;
  conversationId: string;
  senderId: string;
  body: string;
  sentAt: string;
}
export interface Connection {
  id: string;
  fromUserId: string;
  toUserId: string;
  courseId: string;
  status: "Pending" | "Accepted" | "Rejected";
  createdAt: string;
}

export const chatApi = {
  conversations: () => api<Conversation[]>("/api/chat/conversations"),
  messages: (id: string) => api<ChatMessage[]>(`/api/chat/conversations/${id}/messages`),
  send: (id: string, body: string) =>
    api<ChatMessage>(`/api/chat/conversations/${id}/messages`, { method: "POST", body: JSON.stringify({ body }) }),
  openEducator: (courseId: string) =>
    api<Conversation>("/api/chat/conversations/educator", { method: "POST", body: JSON.stringify({ courseId }) }),

  connections: () => api<Connection[]>("/api/chat/connections"),
  requestConnection: (toUserId: string, courseId: string) =>
    api<Connection>("/api/chat/connections", { method: "POST", body: JSON.stringify({ toUserId, courseId }) }),
  accept: (id: string) => api<Connection>(`/api/chat/connections/${id}/accept`, { method: "POST" }),
  reject: (id: string) => api<void>(`/api/chat/connections/${id}/reject`, { method: "POST" }),

  block: (otherUserId: string) => api<void>(`/api/chat/relationships/${otherUserId}/block`, { method: "POST" }),
  mute: (otherUserId: string, muted: boolean) =>
    api<void>(`/api/chat/relationships/${otherUserId}/${muted ? "mute" : "unmute"}`, { method: "POST" }),

  getSettings: () => api<{ dndEnabled: boolean }>("/api/chat/settings"),
  setDnd: (dndEnabled: boolean) =>
    api<{ dndEnabled: boolean }>("/api/chat/settings/dnd", { method: "PUT", body: JSON.stringify({ dndEnabled }) }),
};
