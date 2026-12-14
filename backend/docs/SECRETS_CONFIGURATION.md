# SharannOS — Secrets Configuration Guide
## How to configure secrets safely for Development and Production

---

## Principle

SharannOS follows ASP.NET Core's layered configuration model.

**Secrets are NEVER stored in:**
- `appsettings.json`
- `appsettings.Development.json`
- Any file committed to source control

**Secrets are stored in:**
- `.NET User Secrets` (Development machines only)
- **Environment Variables** (Production, Staging, CI/CD)

---

## Secrets Reference

| Config Key | Purpose | Required |
|---|---|---|
| `AdminSeed:Email` | Initial admin email address | Optional (defaults to existing admin, or admin@sharannos.local) |
| `AdminSeed:Password` | Initial admin login password | REQUIRED when seeding a fresh admin or when ResetPasswordOnStartup=true |
| `AdminSeed:ResetPasswordOnStartup` | If true, resets admin password to configured value on startup | Optional (default: false) |
| `AppSetting:SecretKey` | SMTP authentication password / app password | Required for email features |
| `AppSetting:EmailSeeting:From` | SMTP sender email address | Required for email features |
| `AppSetting:EmailSeeting:SmtpServer` | SMTP server hostname | Required for email features |
| `Payments:Cashfree:ClientId` | Cashfree PG client ID | Required if Cashfree enabled |
| `Payments:Cashfree:ClientSecret` | Cashfree PG client secret | Required if Cashfree enabled |

---

## Development Setup (dotnet user-secrets)

> User secrets are stored outside your repository on your local machine.
> They are NEVER committed to git.

### Step 1: Initialise user secrets for the project

```bash
cd E:\Projects\HotelBooking
dotnet user-secrets init
```

This adds a `UserSecretsId` to `Dotnetdashboard.csproj` (already configured).

### Step 2: Set your secrets

```bash
# Admin credentials (MANDATORY when creating a fresh admin user)
dotnet user-secrets set "AdminSeed:Email" "admin@sharannos.local"
dotnet user-secrets set "AdminSeed:Password" "YourStrongPassword123!"

# SMTP (Gmail example — use an App Password, not your account password)
dotnet user-secrets set "AppSetting:SecretKey" "your-smtp-app-password"
dotnet user-secrets set "AppSetting:EmailSeeting:From" "yoursmtpemail@gmail.com"
dotnet user-secrets set "AppSetting:EmailSeeting:SmtpServer" "smtp.gmail.com"

# Cashfree (only if using online payments)
dotnet user-secrets set "Payments:Cashfree:ClientId" "your-cashfree-client-id"
dotnet user-secrets set "Payments:Cashfree:ClientSecret" "your-cashfree-client-secret"
```

### Step 3: Verify your secrets are set

```bash
dotnet user-secrets list
```

### Mandatory Password Configuration Rule

There is **NO default or fallback password** in SharannOS for either Development or Production.
- If a fresh database has no administrator account, `AdminSeed:Password` is **mandatory** via `dotnet user-secrets` (Development) or environment variables (Production).
- If the administrator already exists in the database, startup succeeds without requiring any seed password unless `ResetPasswordOnStartup=true`.
- If a fresh database is started without `AdminSeed:Password`, the application fails fast at startup with clear instructions on how to set it.
- Passwords must meet the password policy (minimum 8 characters). Raw passwords are never logged.

---

## Production / Staging Setup (Environment Variables)

ASP.NET Core maps environment variables using `__` as the section separator.

### Required Environment Variables (Production)

```bash
# Admin credentials — REQUIRED before first startup on fresh database
AdminSeed__Email=admin@yourhoteldomain.com
AdminSeed__Password=VeryStrongPasswordHere!

# SMTP
AppSetting__SecretKey=smtp-app-password
AppSetting__EmailSeeting__From=noreply@yourhoteldomain.com
AppSetting__EmailSeeting__SmtpServer=smtp.yourprovider.com

# Cashfree (only if Payments:Cashfree:Enabled=true)
Payments__Cashfree__ClientId=your-live-client-id
Payments__Cashfree__ClientSecret=your-live-client-secret
Payments__Cashfree__Environment=production
```

### Example: Linux systemd service override

```ini
[Service]
Environment="AdminSeed__Email=admin@hotel.com"
Environment="AdminSeed__Password=SecureHotelAdminPass2025!"
Environment="AppSetting__SecretKey=smtp-app-password"
Environment="AppSetting__EmailSeeting__From=noreply@hotel.com"
Environment="AppSetting__EmailSeeting__SmtpServer=smtp.gmail.com"
```

### Example: Docker Compose

```yaml
services:
  sharannos:
    image: sharannos:latest
    environment:
      - AdminSeed__Email=admin@hotel.com
      - AdminSeed__Password=${ADMIN_PASSWORD}
      - AppSetting__SecretKey=${SMTP_PASSWORD}
      - AppSetting__EmailSeeting__From=${SMTP_FROM}
      - AppSetting__EmailSeeting__SmtpServer=smtp.gmail.com
```

Use a `.env` file (NOT committed to git) for the `${VARIABLE}` values.

---

## Production Startup Behaviour

If `AdminSeed:Password` is not set in Production, the application will:
1. **Throw `InvalidOperationException` at startup** (will not start)
2. Print a clear error message with instructions

This is intentional — SharannOS will never start in Production with a known default admin password.

---

## Password Policy

Current password policy (`Program.cs`):
- Minimum length: **8 characters**
- No complexity requirements (digits, uppercase, special chars not enforced by policy)

> Admin passwords should still be strong. Example: `SharannHotel@2025!`

---

## Gmail SMTP App Password Setup

If using Gmail for email:
1. Enable 2-Factor Authentication on your Google account
2. Go to: Google Account → Security → App Passwords
3. Create a new App Password for "Mail" and "Windows Computer"
4. Use that 16-character password as `AppSetting:SecretKey`
5. Use your full Gmail address as `AppSetting:EmailSeeting:From`

---

## Security Checklist Before Production Deployment

- [ ] `AdminSeed__Password` set via env var (not in appsettings)
- [ ] `AppSetting__SecretKey` set via env var (not in appsettings)
- [ ] `App_Data/*.db` excluded from git (see .gitignore)
- [ ] HTTPS certificate configured and trusted
- [ ] `AdminSeed:ResetPasswordOnStartup` is `false` in production config
- [ ] Cashfree environment set to `production` (not `sandbox`) if live payments enabled
- [ ] Admin user changes their password after first login

---

*Document: SECRETS_CONFIGURATION.md — SharannOS Engineering*
