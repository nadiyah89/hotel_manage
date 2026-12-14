# SharannOS Production Readiness Notes

## Schema Strategy

SharannOS currently uses a startup schema upgrader plus EF model configuration. For production, the startup upgrader is treated as the authoritative additive compatibility layer for the current application line:

- It must only add missing tables, columns, and indexes.
- It must not drop production tables or columns automatically.
- It must remain idempotent so repeated restarts are safe.
- Failures must surface during startup and be logged.
- Destructive data migrations require an explicit reviewed migration/runbook outside automatic startup.

EF migrations remain historical/reference artifacts unless the deployment runbook explicitly chooses an EF migration path for a future release.

## Production Configuration

Production must provide configuration outside source control:

- `Database:Provider=SqlServer`
- `ConnectionStrings:DefaultConnection`
- `GuestPortal:PublicBaseUrl` as an HTTPS public domain
- `GuestPortal:AllowDevelopmentLanFallback=false`
- `DataProtection:KeyRingPath` pointing to durable storage outside the deployment directory
- payment credentials only when payments are intentionally enabled

The application fails startup in Production when these required values are missing or unsafe.

## DataProtection

Guest QR tokens depend on ASP.NET Core DataProtection keys. Production key storage must survive:

- app restart
- server restart
- deployment replacement
- IIS application pool recycle

For multiple app instances, all instances must share the same key ring. Do not commit keys and do not keep them only in a disposable deployment folder.

## Reverse Proxy and HTTPS

Production should run behind IIS, Nginx, or a load balancer with forwarded headers enabled:

- `X-Forwarded-For`
- `X-Forwarded-Proto`
- `X-Forwarded-Host`

Guest QR URLs must be generated from the configured HTTPS `GuestPortal:PublicBaseUrl`, not from localhost, loopback, or LAN fallback.

## Backup and Restore

SQL Server backup/restore remains an infrastructure responsibility. The production runbook must define:

- full backup cadence
- transaction log backup cadence where recovery point objectives require it
- retention period
- encrypted/off-host storage
- periodic restore verification into staging

Application deployment must never overwrite or delete the production database.

## Staging

Staging should be production-like:

- SQL Server staging database
- staging HTTPS public URL
- persistent DataProtection keys
- sandbox payment gateway credentials
- `AdminSeed:ResetPasswordOnStartup=false`

Never use production payment credentials in staging.
