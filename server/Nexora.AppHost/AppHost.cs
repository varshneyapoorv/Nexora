var builder = DistributedApplication.CreateBuilder(args);

// ── Infrastructure resources ────────────────────────────────────────────────
// One Postgres server, one logical database per service (plan.md §2/§3).
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithPgAdmin();

var identityDb = postgres.AddDatabase("identity-db");
var catalogDb  = postgres.AddDatabase("catalog-db");
var paymentsDb = postgres.AddDatabase("payments-db");
var learningDb = postgres.AddDatabase("learning-db");
var mediaDb    = postgres.AddDatabase("media-db");
var chatDb     = postgres.AddDatabase("chat-db");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithDataVolume()
    .WithManagementPlugin();

// Redis: progress buffer (Learning) + SignalR backplane (Chat) — docs/COST.md §4.
var redis = builder.AddRedis("redis");

// Object storage (M6): MinIO locally, Cloudflare R2 at deploy — same S3 API.
// Dev-only credentials; R2 keys land via secret store (m6.md PENDING).
var minio = builder.AddContainer("minio", "minio/minio")
    .WithArgs("server", "/data")
    .WithEnvironment("MINIO_ROOT_USER", "nexora-dev")
    .WithEnvironment("MINIO_ROOT_PASSWORD", "nexora-dev-storage-secret")
    .WithHttpEndpoint(port: 9000, targetPort: 9000, name: "s3")
    .WithVolume("nexora-minio-data", "/data");

// Shared internal-API token (S2 stopgap until M10 per-service identity):
// generated fresh per run, injected only into services that expose or call
// /internal/* — never a config file, never committed.
var internalToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

// ── Services (each owns exactly one database — never another's) ─────────────
var identity = builder.AddProject<Projects.Nexora_Identity_Api>("identity")
    .WithReference(identityDb).WaitFor(identityDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithEnvironment("InternalAuth__Token", internalToken);

var catalog = builder.AddProject<Projects.Nexora_Catalog_Api>("catalog")
    .WithReference(catalogDb).WaitFor(catalogDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(identity) // resolve Identity's JWKS endpoint (JWT validation)
    .WithEnvironment("InternalAuth__Token", internalToken);

var payments = builder.AddProject<Projects.Nexora_Payments_Api>("payments")
    .WithReference(paymentsDb).WaitFor(paymentsDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(identity)  // JWKS discovery (M3 rule) + /internal payout reads
    .WithReference(catalog)   // /internal course read at order creation (§1.3)
    .WithEnvironment("InternalAuth__Token", internalToken);

var learning = builder.AddProject<Projects.Nexora_Learning_Api>("learning")
    .WithReference(learningDb).WaitFor(learningDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(redis)
    .WithReference(identity) // JWKS discovery (M3 rule)
    .WithEnvironment("InternalAuth__Token", internalToken); // exposes /internal (M6)

// Stream-cookie signing secret (path-scoped HLS cookies, hardened §2.3) —
// per-run like the internal token; secret store at deploy.
var streamCookieSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

var media = builder.AddProject<Projects.Nexora_Media_Api>("media")
    .WithReference(mediaDb).WaitFor(mediaDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(identity)   // JWKS discovery (M3 rule)
    .WithReference(catalog)    // /internal stream-facts fallback
    .WithReference(learning)   // /internal enrollment checks (Z6)
    .WithEnvironment("InternalAuth__Token", internalToken)
    .WithEnvironment("Stream__CookieSecret", streamCookieSecret)
    .WithEnvironment("Storage__Endpoint", minio.GetEndpoint("s3"))
    .WithEnvironment("Storage__AccessKey", "nexora-dev")
    .WithEnvironment("Storage__SecretKey", "nexora-dev-storage-secret");

// Catalog → Media /internal (asset-ownership check at lesson attach, Z2).
// Added after `media` exists; the reverse ref (media→catalog) is above.
catalog.WithReference(media);

var chat = builder.AddProject<Projects.Nexora_Chat_Api>("chat")
    .WithReference(chatDb).WaitFor(chatDb)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(redis)          // SignalR backplane (plan §9b)
    .WithReference(identity)       // JWKS discovery (M3 rule) — the hub is JWT-authed
    .WithReference(learning)       // /internal enrollment snapshot for the reconciler (M10/M2)
    .WithEnvironment("InternalAuth__Token", internalToken);

// Ephemeral FFmpeg worker — consumes VideoUploaded, emits VideoReady (plan.md §9).
// Reads raw from quarantine, writes HLS to the private media bucket (same MinIO/R2
// as Media). Deploy: scale-to-zero tier (COST.md §3), KEDA on queue depth.
builder.AddProject<Projects.Nexora_TranscodeWorker>("transcode-worker")
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithEnvironment("Storage__Endpoint", minio.GetEndpoint("s3"))
    .WithEnvironment("Storage__AccessKey", "nexora-dev")
    .WithEnvironment("Storage__SecretKey", "nexora-dev-storage-secret");

// ── Gateway — the ONLY public entry point (CLAUDE.md invariant #1) ──────────
var gateway = builder.AddProject<Projects.Nexora_Gateway>("gateway")
    .WithExternalHttpEndpoints()
    .WithReference(identity)
    .WithReference(catalog)
    .WithReference(payments)
    .WithReference(learning)
    .WithReference(media)
    .WithReference(chat);

// ── React SPA (m4.md decision: Aspire runs the Vite dev server; Vite proxies
//    /api/* to the injected gateway URL, so the browser stays same-origin).
//    Aspire 13 renamed AddNpmApp → AddViteApp (+ WithNpm for npm install). ───
builder.AddViteApp("client", "../../client")
    .WithNpm()
    .WithReference(gateway).WaitFor(gateway)
    .WithHttpEndpoint(env: "PORT", port: 5173)
    .WithExternalHttpEndpoints();

builder.Build().Run();
