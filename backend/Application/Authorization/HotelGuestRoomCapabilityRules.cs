using Dotnetdashboard.ViewModels.GuestPortal;

namespace Dotnetdashboard.Application.Authorization;

public static class HotelGuestRoomCapabilityRules
{
    // Called after cryptographic token validation, using current server-owned room facts.
    public static string? Validate(GuestAccessTokenPayload payload, int? actualRoomId, int? actualPropertyId,
        int? activeStatus, int? currentKeyVersion)
    {
        if (actualRoomId != payload.RoomId || !actualRoomId.HasValue || actualPropertyId != payload.PropertyId || activeStatus != 1)
            return "This room QR code does not belong to this property or no longer points to an active room.";
        if ((payload.Mode == GuestPortalQrModes.TentCard || payload.TokenVersion >= 2) && payload.QrKeyVersion != currentKeyVersion)
            return "This room QR code has been retired or rotated by hotel management. Please request a refreshed card or contact front desk.";
        if (payload.Mode != GuestPortalQrModes.TentCard && payload.TokenVersion == 1 && currentKeyVersion > 1)
            return "This legacy room QR code has been retired by hotel management.";
        return null;
    }
}
