# SHARANNOS — SaaS PRODUCTION READINESS CHECKLIST

This checklist establishes the non-negotiable operational, architectural, security, and infrastructural gates required prior to deploying SharannOS into live, multi-tenant production hosting.

---

## 1. Hosting & Environment Configuration

- [ ] **Target OS & Runtimes:** Linux (Ubuntu 22.04 LTS / Debian 12) or Windows Server 2022 with .NET 8.0 Runtime installed.
- [ ] **Reverse Proxy & SSL:** Nginx, Caddy, or Azure Application Gateway terminating TLS 1.3 with automated Let's Encrypt renewal.
- [ ] **HTTPS Redirection & HSTS:** `app.UseHsts()` and `app.UseHttpsRedirection()` active with `Strict-Transport-Security: max-age=31536000; includeSubDomains; preload`.
- [ ] **Secure Cookies:** `Cookie.SecurePolicy = CookieSecurePolicy.Always`, `Cookie.HttpOnly = true`, `Cookie.SameSite = SameSiteMode.Lax` (or `Strict`).
- [ ] **Security Headers:**
  - `X-Content-Type-Options: nosniff`
  - `X-Frame-Options: SAMEORIGIN` (or `DENY`)
  - `Referrer-Policy: strict-origin-when-cross-origin`
  - `Permissions-Policy: camera=(), microphone=(), geolocation=(self)`

---

## 2. Secrets Management & Credentials

- [ ] **Zero Hardcoded Secrets:** Verify no database passwords, JWT signing keys, Cashfree API secrets, or SMTP credentials exist in source code or `appsettings.json`.
- [ ] **Secrets Vault Provider:** Azure Key Vault, AWS Secrets Manager, HashiCorp Vault, or securely injected Kubernetes secrets / Docker environment variables.
- [ ] **Database Connection Strings:** Production SQL Server connection string stored exclusively in secrets store with encryption enabled (`Encrypt=True;TrustServerCertificate=False`).
- [ ] **Cashfree Credentials:** Live Client ID and Secret securely loaded into `CashfreeOptions`.
- [ ] **Meta WhatsApp API:** System User permanent access token and Webhook verification secret loaded into `WhatsAppOptions`.

---

## 3. Data Protection & Horizontal Scalability

- [ ] **Distributed Key Ring:** For multi-instance deployments (load-balanced app servers or Kubernetes pods), ASP.NET Core DataProtection keys must **NOT** reside on the local filesystem.
- [ ] **Key Storage Provider:** Configure `AddDataProtection().PersistKeysToDbContext<ApplicationDbContext>()` or `PersistKeysToStackExchangeRedis()` with encryption at rest via Azure Key Vault / AWS KMS key.
- [ ] **Session & Cache Consistency:** Use Redis or distributed memory cache for shared session and tenant cache states.

---

## 4. Database Operations & Resilience

- [ ] **Provider:** Production uses Microsoft SQL Server 2019/2022 or Azure SQL Database (SQLite is strictly for local dev/testing).
- [ ] **Automated Upgrades:** Ensure `DatabaseSchemaUpgrader` runs on initial deploy or run pre-flight SQL deployment scripts before traffic routing.
- [ ] **Backup Schedule:**
  - Automated point-in-time recovery (PITR) with transaction log backups every 15 minutes.
  - Daily differential backups.
  - Weekly full automated backups replicated to geo-redundant storage.
- [ ] **Restore Drills:** Documented and verified drill restoring a production database snapshot to a staging environment in under 30 minutes.

---

## 5. Observability, Logging & Monitoring

- [ ] **Structured Logging:** Serilog / OpenTelemetry writing structured JSON logs with Correlation IDs and Tenant context.
- [ ] **Zero PII in Logs:** Verify that guest Aadhaar/passport numbers, credit card tokens, and staff passwords are never logged (`[Destructure]` sanitization).
- [ ] **Health Check Endpoints:**
  - `/health/live`: Application process liveness check.
  - `/health/ready`: Dependency check verifying SQL database connectivity and Redis readiness.
- [ ] **Alerting Thresholds:** Automated alerts (PagerDuty / Slack / Email) for:
  - Error rate spike (> 1% of total requests over 5 minutes).
  - Night Audit failure or aborted business day rollover.
  - High database connection pool utilization (> 85%).
  - Outbox failure backlog (> 50 unconsumed messages).

---

## 6. Background Workers & Outbox Supervision

- [ ] **Graceful Shutdown:** `IHostApplicationLifetime` handlers registered so long-running operations complete before worker termination.
- [ ] **Job Idempotency:** Night audit processing, folio charges, and WhatsApp outbox dispatches enforce strict idempotency keys to prevent duplicates during restarts.
- [ ] **Worker Isolation:** High-volume workers (e.g. bulk notifications or analytics aggregators) separated into standalone worker processes or background services.

---

## 7. Incident Response & Disaster Recovery

- [ ] **Rollback Runbook:** Documented blue/green deployment strategy allowing instant rollback to previous container image or deployment slot upon post-deploy anomaly.
- [ ] **Emergency Read-Only Mode:** Capability to place hotel operations into offline/read-only mode during major database maintenance.
- [ ] **Platform Admin Emergency Escalation:** Dual-control superadmin credentials stored in enterprise password manager with hardware MFA (FIDO2 / YubiKey).
