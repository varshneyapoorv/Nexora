import { HubConnectionBuilder, HubConnectionState, type HubConnection } from "@microsoft/signalr";
import { useEffect, useRef, useState } from "react";

import { getAccessToken } from "@/lib/token";

import type { ChatMessage } from "./api";

/** Connects to the SignalR chat hub (same-origin, via the gateway) and invokes
 * onMessage for every pushed message. The hub authenticates from the access token
 * (sent as ?access_token on the ws handshake — the server reads it there). */
export function useChatHub(onMessage: (m: ChatMessage) => void) {
  const [connected, setConnected] = useState(false);
  const connRef = useRef<HubConnection | null>(null);
  const handlerRef = useRef(onMessage);
  handlerRef.current = onMessage;

  useEffect(() => {
    const conn = new HubConnectionBuilder()
      .withUrl("/hubs/chat", { accessTokenFactory: () => getAccessToken() ?? "" })
      .withAutomaticReconnect()
      .build();

    conn.on("messageReceived", (m: ChatMessage) => handlerRef.current(m));
    conn.onreconnected(() => setConnected(true));
    conn.onclose(() => setConnected(false));

    let cancelled = false;
    conn.start().then(() => { if (!cancelled) setConnected(true); }).catch(() => setConnected(false));
    connRef.current = conn;

    return () => {
      cancelled = true;
      conn.stop();
    };
  }, []);

  async function send(conversationId: string, body: string) {
    const conn = connRef.current;
    if (conn?.state === HubConnectionState.Connected) {
      await conn.invoke("SendMessage", conversationId, body);
      return true; // pushed back via messageReceived
    }
    return false; // caller falls back to the REST send
  }

  return { connected, send };
}
