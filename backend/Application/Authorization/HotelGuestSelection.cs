using System.Text.Json;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.DataProtection;

namespace Dotnetdashboard.Application.Authorization;

/// <summary>Public booking-selection proof only. It never authorizes resident services or an existing booking.</summary>
public sealed class HotelGuestSelection(IDataProtectionProvider provider, TimeProvider? clock = null)
{
    private readonly IDataProtector protector = provider.CreateProtector("SharannOS.LegacyGuest.BookingSelection.v1");
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record Selection(int RoomId, int PropertyId, DateTimeOffset Expires);
    public string Issue(int roomId, int propertyId) => protector.Protect(JsonSerializer.Serialize(new Selection(roomId, propertyId, time.GetUtcNow().AddMinutes(30))));
    public bool Allows(string? token, int roomId, int propertyId)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096) return false;
        try
        {
            var payload = JsonSerializer.Deserialize<Selection>(protector.Unprotect(token));
            return payload != null && payload.RoomId == roomId && payload.PropertyId == propertyId && payload.Expires > time.GetUtcNow();
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or ArgumentException or FormatException) { return false; }
    }

    public static GuestBooking Booking(GuestBooking input, int roomId, int propertyId, string roomName) => new()
    {
        RoomId = roomId, RoomName = roomName, PropertyId = propertyId,
        GuestName = input.GuestName, MobileNo = input.MobileNo, Email = input.Email,
        CheckInDate = input.CheckInDate, CheckOutDate = input.CheckOutDate, Adults = input.Adults, Children = input.Children,
        SpecialRequest = input.SpecialRequest, Source = ReservationSource.GuestRoomRequest, Status = BookingStatus.Pending,
        PaymentGuaranteeType = "PayAtHotel", PaymentStatus = "Pending", CreatedAt = DateTime.UtcNow
    };

    public static FoodOrder Order(FoodOrder input, int roomId, int propertyId, string roomName, string guestName, string phone) => new()
    {
        RoomId = roomId, PropertyId = propertyId, RoomName = roomName, GuestName = guestName, MobileNo = phone,
        Notes = input.Notes, PaymentMethod = string.IsNullOrWhiteSpace(input.PaymentMethod) ? "Pay At Hotel" : input.PaymentMethod.Trim(),
        PaymentStatus = input.PaymentMethod?.Trim() == "Online Gateway" ? "Awaiting Verification" : "Pending",
        Status = "New", PublicToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), CreatedAt = DateTime.UtcNow,
        CashfreeOrderId = $"FOOD-{Guid.NewGuid():N}"[..31]
    };
}
