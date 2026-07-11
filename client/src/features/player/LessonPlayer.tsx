import type Hls from "hls.js";
import { useEffect, useRef, useState } from "react";

import { ApiError } from "@/lib/api";

import { playerApi, type StreamGrant } from "./api";

interface LessonPlayerProps {
  lessonId: string;
  /** Resume position (seconds) — applied once per lesson load. */
  startAtSec?: number;
  /** Called (throttled ~5s by the caller's wiring) with playback position. */
  onProgress?: (positionSec: number, ended: boolean) => void;
}

type PlayerState =
  | { phase: "loading" }
  | { phase: "youtube"; videoId: string }
  | { phase: "hls"; playlistUrl: string }
  | { phase: "processing" }
  | { phase: "none" }
  | { phase: "denied"; message: string };

/** Plays one lesson: YouTube iframe or HLS via hls.js with cookie renewal.
 * The grant call IS the authorization — denial here is the server's decision. */
export function LessonPlayer({ lessonId, startAtSec = 0, onProgress }: LessonPlayerProps) {
  const [state, setState] = useState<PlayerState>({ phase: "loading" });
  const videoRef = useRef<HTMLVideoElement>(null);
  const lastSavedRef = useRef(0);

  // Acquire the grant (and the stream cookie) for this lesson.
  useEffect(() => {
    let cancelled = false;
    setState({ phase: "loading" });
    playerApi
      .grant(lessonId)
      .then((grant: StreamGrant) => {
        if (cancelled) return;
        if (grant.type === "youtube" && grant.youTubeVideoId) {
          setState({ phase: "youtube", videoId: grant.youTubeVideoId });
        } else if (grant.type === "hls" && grant.playlistUrl) {
          setState({ phase: "hls", playlistUrl: grant.playlistUrl });
        } else {
          setState({ phase: grant.type === "processing" ? "processing" : "none" });
        }
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        const message =
          err instanceof ApiError
            ? (err.problem?.title ?? "You can't watch this lesson.")
            : "Couldn't load this lesson.";
        setState({ phase: "denied", message });
      });
    return () => {
      cancelled = true;
    };
  }, [lessonId]);

  // HLS attach + ≤60s cookie renewal loop (server re-checks enrollment each time).
  useEffect(() => {
    if (state.phase !== "hls" || !videoRef.current) return;

    const video = videoRef.current;
    let hls: Hls | null = null;
    let cancelled = false;

    // hls.js is ~500 kB — loaded only when an HLS lesson actually plays.
    (async () => {
      const { default: HlsCtor } = await import("hls.js");
      if (cancelled) return;
      if (HlsCtor.isSupported()) {
        hls = new HlsCtor();
        hls.loadSource(state.playlistUrl);
        hls.attachMedia(video);
      } else if (video.canPlayType("application/vnd.apple.mpegurl")) {
        video.src = state.playlistUrl; // Safari native HLS
      } else {
        setState({ phase: "denied", message: "This browser can't play HLS video." });
        return;
      }
      if (startAtSec > 0) video.currentTime = startAtSec;
    })();

    const renewal = setInterval(async () => {
      try {
        await playerApi.grant(lessonId); // refreshes the path-scoped cookie
      } catch {
        // Renewal denied (e.g. refunded mid-session) — stop within the ≤60s bound.
        video.pause();
        setState({ phase: "denied", message: "Your access to this lesson has ended." });
      }
    }, 45_000);

    return () => {
      cancelled = true;
      clearInterval(renewal);
      hls?.destroy();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state.phase === "hls" ? state.playlistUrl : null, lessonId]);

  // Progress heartbeat: at most one report ~5s (plan §9 — buffered server-side).
  function handleTimeUpdate() {
    const video = videoRef.current;
    if (!video || !onProgress) return;
    const now = Date.now();
    if (now - lastSavedRef.current >= 5_000) {
      lastSavedRef.current = now;
      onProgress(video.currentTime, false);
    }
  }

  switch (state.phase) {
    case "loading":
      return <div className="flex aspect-video items-center justify-center rounded-lg bg-muted animate-pulse" />;
    case "youtube":
      return (
        <iframe
          className="aspect-video w-full rounded-lg"
          src={`https://www.youtube-nocookie.com/embed/${encodeURIComponent(state.videoId)}?rel=0`}
          title="Lesson video"
          allow="accelerometer; encrypted-media; picture-in-picture"
          allowFullScreen
        />
      );
    case "hls":
      return (
        <video
          ref={videoRef}
          className="aspect-video w-full rounded-lg bg-black"
          controls
          onTimeUpdate={handleTimeUpdate}
          onPause={() => videoRef.current && onProgress?.(videoRef.current.currentTime, false)}
          onEnded={() => videoRef.current && onProgress?.(videoRef.current.duration, true)}
        />
      );
    case "processing":
      return (
        <Placeholder title="Video is processing" body="This lesson's video is being prepared. Check back soon." />
      );
    case "none":
      return <Placeholder title="No video yet" body="The educator hasn't attached a video to this lesson." />;
    case "denied":
      return <Placeholder title="Not available" body={state.message} />;
  }
}

function Placeholder({ title, body }: { title: string; body: string }) {
  return (
    <div className="flex aspect-video flex-col items-center justify-center gap-1 rounded-lg bg-muted text-center">
      <p className="font-medium">{title}</p>
      <p className="text-sm text-muted-foreground">{body}</p>
    </div>
  );
}
