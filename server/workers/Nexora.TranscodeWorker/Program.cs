using MassTransit;
using Nexora.TranscodeWorker.Consumers;
using Nexora.TranscodeWorker.Storage;
using Nexora.TranscodeWorker.Transcoding;

var builder = Host.CreateApplicationBuilder(args);

// OpenTelemetry, health, resilience (Nexora.ServiceDefaults) — non-web host.
builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

// Object storage (MinIO dev / R2 deploy — same S3 code, config swap).
builder.Services.AddOptions<StorageOptions>().BindConfiguration(StorageOptions.SectionName);
if (!isTesting)
    builder.Services.AddSingleton<IWorkerStorage, S3WorkerStorage>();

builder.Services.AddSingleton<ITranscoder, FfmpegTranscoder>();

// MassTransit: consumes VideoUploaded, publishes VideoReady / VideoTranscodeFailed.
// No DB ⇒ no outbox: publish-from-consumer + Media's idempotent VideoReady handling
// make re-delivery safe. Tests provide their own harness.
if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddConsumer<VideoUploadedConsumer>();
        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            // One transcode at a time per instance — CPU-bound; scale out by adding
            // instances (deploy: KEDA on queue depth), not per-instance concurrency.
            cfg.PrefetchCount = 1;
            // Transient faults (storage/network) propagate → retry with backoff instead
            // of losing the job; deterministic input failures throw TranscodeInputException
            // and are handled in-consumer, so they don't burn retries (review #1).
            cfg.UseMessageRetry(r => r.Exponential(5, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(5)));
            cfg.ConfigureEndpoints(context);
        });
    });
}

var host = builder.Build();
host.Run();

public partial class Program; // for the test host
