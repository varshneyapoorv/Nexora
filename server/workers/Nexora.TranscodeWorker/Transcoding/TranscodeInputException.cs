namespace Nexora.TranscodeWorker.Transcoding;

/// <summary>A DETERMINISTIC failure of the input itself — ffmpeg/ffprobe non-zero
/// exit, watchdog kill, or a missing binary. Retrying won't help, so the consumer
/// turns this into `VideoTranscodeFailed` and ACKs. Everything else (storage
/// download/upload, network blips) is TRANSIENT — it propagates so MassTransit
/// retries with backoff instead of permanently failing a multi-GB upload (review #1).</summary>
public sealed class TranscodeInputException(string message) : Exception(message);
