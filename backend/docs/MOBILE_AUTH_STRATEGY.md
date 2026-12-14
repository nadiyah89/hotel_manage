# SharannOS Mobile & Multi-Surface Authentication Strategy

> **Status**: Technical Architecture & Security Specification  
> **Security Baseline**: Zero Static Tokens, Short-Lived JWT Access Tokens, Rotating Refresh Tokens, Cryptographic Device Fingerprinting.

---

## 1. Dual-Authentication Paradigm

SharannOS employs a dual-mode authentication boundary:

```
┌────────────────────────────────────────────────────────────────────────────────┐
│                              SHARANNOS GATEWAY                                 │
└───────────────────────┬────────────────────────────────┬───────────────────────┘
                        │                                │
            Cookie Authentication               JWT Bearer Authentication
           (SameSite=Lax, HttpOnly)             (Authorization: Bearer <token>)
                        │                                │
                        ▼                                ▼
              Existing Web Admin / MVC         Mobile Apps & REST API
              - Browser Back-office            - Owner Mobile App
              - Staff Desktop Workstations     - Manager / Staff Mobile App
                                               - Guest Digital Services
```

* **Web Admin**: Continues using ASP.NET Core Identity Cookie authentication. No breaking changes to existing web controllers or views.
* **Mobile & REST API**: Uses standard OAuth2/OIDC JWT Bearer tokens with cryptographic signature validation.

---

## 2. Token Lifecycles & Security Constraints

| Token Type | Lifespan | Storage Mechanism | Transmission | Rotation Policy |
| :--- | :--- | :--- | :--- | :--- |
| **Access Token** | 15 minutes | Memory only (Kept in app runtime memory) | `Authorization: Bearer <jwt>` | Issued fresh on every refresh. Never persisted to disk. |
| **Refresh Token** | 14 days (Staff) / 30 days (Owner) | Secure Keychain (iOS) / EncryptedSharedPreferences (Android) | Request body to `/api/v1/auth/refresh` | **Strict Rotation**: Single-use. Old token invalidated immediately upon use. |
| **Guest Stay Token** | Duration of active stay + 2 hours post-checkout | Secure Web Storage / App sandbox | `Authorization: Bearer <guest-jwt>` | Invalidated immediately upon stay departure and folio closure. |

### Access Token Claims Schema
```json
{
  "sub": "user_guid_12345",
  "email": "manager@sharannos.com",
  "name": "Arun Kumar",
  "role": "GeneralManager",
  "property_id": 1,
  "permissions": [
    "Reservations.View",
    "Reservations.Create",
    "Guest.CheckIn",
    "Guest.CheckOut",
    "Housekeeping.View",
    "Billing.View",
    "Billing.TakePayment",
    "Owner.ViewPortfolio"
  ],
  "device_id": "dev_ios_987654",
  "session_id": "sess_89abcdef",
  "iat": 1789104000,
  "exp": 1789104900,
  "iss": "https://api.sharannos.com",
  "aud": "https://api.sharannos.com"
}
```

---

## 3. Refresh Token Rotation & Replay Attack Defense

1. **One-Time Use (RTR - Refresh Token Rotation)**: Every time a refresh token is submitted to `/api/v1/auth/refresh`, the server revokes that specific token and issues a brand-new cryptographically random refresh token.
2. **Replay Detection & Family Revocation**: If an already-used or revoked refresh token is presented (indicating a possible stolen token), the backend flags a breach, revokes the **entire token family**, and terminates all sessions on that device immediately.
3. **Database Entity: `UserDeviceSession`**:
   * `Id`: UUID
   * `UserId`: Identity User GUID
   * `DeviceId`: Hardware/App instance identifier
   * `DeviceModel`: e.g. "iPhone 15 Pro, iOS 18.2"
   * `RefreshTokenHash`: SHA-256 hash of current refresh token
   * `FamilyId`: UUID grouping rotation iterations
   * `IsRevoked`: Boolean
   * `CreatedAt`, `LastUsedAt`, `ExpiresAt`, `IpAddress`

---

## 4. Checked-In Guest Digital Services Authentication

Guests do not have staff user accounts in `AspNetUsers`. Instead, guest access uses stay-scoped cryptographically signed credentials.

### Guest Stay Authentication Flow
```
1. Guest scans in-room QR code (contains encrypted RoomId + StayKey)
   or enters Room Number + Registered Mobile Number.
2. Server queries:
   SELECT Id FROM CheckIns 
   WHERE RoomId = @RoomId 
     AND MobileNo = @Phone 
     AND Id NOT IN (SELECT CheckInId FROM StayDepartures);
3. If active stay found, issue Guest Session Token:
   Claims:
   - "scope": "guest_resident"
   - "stay_id": 42
   - "room_id": 101
   - "room_name": "Royal Suite 101"
   - "guest_name": "Dr. Vikram Seth"
   - "exp": Stay.CheckOutDate + 2 hours
4. Guest API requests are automatically scoped to stay_id:
   - Order Food -> Can only charge to Folio 42
   - Request Towels -> Room 101 only
   - View Folio -> Shows only Folio 42 (internal remarks stripped)
```

---

## 5. Security Antipatterns Avoided

* **No Static Master Keys**: Mobile applications never ship with hardcoded API secrets or master bypass keys.
* **Identity DB Isolation**: Passwords, password hashes, security stamps, and two-factor secrets are NEVER returned over mobile API endpoints.
* **Instant Staff Revocation**: When a staff member is marked inactive or password reset in Admin, all active sessions and refresh tokens for that user ID are invalidated immediately.
