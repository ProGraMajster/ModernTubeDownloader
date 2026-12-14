# Signed yt-dlp runtime profiles

The Windows ToolManager reads a signed generation alongside the embedded 2026.12.06 and 2026.12.12 profiles. A candidate needs an exact PE architecture, version, executable SHA-256, compiled catalog identity and supported policy identifiers. An active lease holds the inspected executable handle through process completion. A later update or withdrawal affects new admissions.

The envelope contains a signer ID, base64 JSON payload and ECDSA P-256/SHA-256 signature over the exact payload bytes. The manifest binds the signer, schema, generation, issue/expiry times, catalog/parser, approved releases, qualification identifiers and cumulative withdrawn versions and digests. The cache uses flush-and-replace. A corrupt durable envelope fails closed. Expiration drops signed additions and keeps withdrawals. Accepted generations cannot move backward through refresh. An OS owner who replaces or deletes the profile store is outside that protection.

Rotation uses pretrusted public SPKI anchors with disjoint generation ranges. The owner provisions the production anchors in a reviewed build. This checkout has no production root or manifest. Once pinned, the existing Tools update check can retrieve the yt-dlp runtime profile asset from the project's latest GitHub release.

Run `dotnet run --file scripts/YtDlpRuntimeProfile.cs -- generate <catalog.json> <key-id> <generation> <draft.json>`, then `sign <draft> <private.pem> <envelope>` and `verify <envelope> <public.pem>`. Use the embedded parser catalog in ModernTubeDownloader/Resources. The verification command checks the signature. The application additionally enforces acceptance, generation, expiry, policy and catalog requirements. Keep the private key outside the repository.

The file-based .NET 11 commands use explicit JSON writers. Stage 3E verified the three commands on an isolated test key and rejected a signature after replacing the payload.

[.NET signature format](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dsasignatureformat)
