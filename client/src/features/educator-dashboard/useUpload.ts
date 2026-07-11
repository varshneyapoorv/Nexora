import { useState } from "react";

import { ApiError } from "@/lib/api";

import { educatorApi, type AssetStatusResponse } from "./api";

export type UploadPhase =
  | { phase: "idle" }
  | { phase: "requesting" }
  | { phase: "uploading" }
  | { phase: "validating" }
  | { phase: "processing"; assetId: string } // validated → transcoding (M7)
  | { phase: "ready"; assetId: string; qualities: string | null }
  | { phase: "rejected"; reason: string }
  | { phase: "error"; message: string };

const POLL_MS = 3000;
const POLL_MAX = 200; // ~10 min ceiling for a transcode

/** Drives the M6/M7 pipeline from the browser: presign → PUT bytes to storage →
 * complete (server validates via ffprobe) → poll until Ready/Failed. */
export function useUpload() {
  const [state, setState] = useState<UploadPhase>({ phase: "idle" });

  async function upload(file: File): Promise<string | null> {
    try {
      setState({ phase: "requesting" });
      const { assetId, uploadUrl } = await educatorApi.createUpload(file.name, file.type, file.size);

      // PUT bytes straight to storage (MinIO/R2) — must send the signed Content-Type.
      setState({ phase: "uploading" });
      const put = await fetch(uploadUrl, { method: "PUT", body: file, headers: { "Content-Type": file.type } });
      if (!put.ok) throw new Error(`Storage upload failed (${put.status}).`);

      // Server stats + ffprobe-validates the quarantined object.
      setState({ phase: "validating" });
      let status = await educatorApi.completeUpload(assetId);
      status = await pollUntilTerminal(assetId, status);

      switch (status.status) {
        case "Ready":
          setState({ phase: "ready", assetId, qualities: status.qualities });
          return assetId;
        case "Validated":
        case "Quarantined":
          setState({ phase: "processing", assetId }); // transcode still running (M7)
          return assetId;
        case "Rejected":
        case "TranscodeFailed":
          setState({ phase: "rejected", reason: status.rejectReason ?? "Upload was rejected." });
          return null;
        default:
          setState({ phase: "error", message: "Unexpected upload state." });
          return null;
      }
    } catch (err) {
      setState({
        phase: "error",
        message: err instanceof ApiError ? (err.problem?.title ?? "Upload failed.") : (err as Error).message,
      });
      return null;
    }
  }

  async function pollUntilTerminal(assetId: string, current: AssetStatusResponse): Promise<AssetStatusResponse> {
    let status = current;
    for (let i = 0; i < POLL_MAX; i++) {
      if (status.status === "Ready" || status.status === "Rejected" || status.status === "TranscodeFailed") return status;
      if (status.status === "Validated") setState({ phase: "processing", assetId });
      await new Promise((r) => setTimeout(r, POLL_MS));
      status = await educatorApi.assetStatus(assetId);
    }
    return status;
  }

  function reset() {
    setState({ phase: "idle" });
  }

  return { state, upload, reset };
}
