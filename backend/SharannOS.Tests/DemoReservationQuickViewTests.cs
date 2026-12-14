using System.Text.Json;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace SharannOS.Tests;

public class DemoReservationQuickViewTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class TempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext c) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext c, IDictionary<string, object> data) { }
    }
    private static GuestBookingsController Controller(DemoWorkspace w)
    {
        var c = new GuestBookingsController(tenantContext: new DemoTenantContext(), demo: w);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        c.TempData = new TempDataDictionary(c.HttpContext, new TempDataProvider()); return c;
    }
    private static DemoStayInput Stay(DemoWorkspace w) => new("DEMO-PROPERTY-1", "DEMO-CATEGORY-1", w.Today(), w.Today().AddDays(2), 1, 1, 0, "Fictional guest", "9999999999", "demo@example.invalid");
    private static JsonElement Json(JsonResult r) => JsonSerializer.SerializeToElement(r.Value);

    [Fact]
    public async Task QuickViewMatchesAllDrawerFieldsAndSharedCheckInEligibilityWithoutEf()
    {
        var w = new DemoWorkspace(new Clock()); var s = Stay(w);
        var b = w.StaffCreate(s.PropertyId, s, null, false); var id = w.NumericKey(b.Id);
        var c = Controller(w);
        var json = Json(Assert.IsType<JsonResult>(await c.QuickView(id)));
        foreach (var field in new[] { "id", "reference", "guestName", "mobileNo", "email", "status", "source", "sourceLabel", "checkInDate", "checkOutDate", "nights", "adults", "children", "boardPlan", "specialRequest", "guestPreferences", "arrivalEstimatedTime", "subTotal", "taxAmount", "grandTotal", "enhancements", "enhancementsTotal", "paymentGuaranteeType", "paymentStatus", "roomCategoryId", "assignedRoomId", "assignedRoomName", "roomCategory", "roomCleanliness", "isRoomReady", "canCheckIn", "vipTier", "hasTransport", "transportStatus" })
            Assert.True(json.TryGetProperty(field, out _), field);
        Assert.False(json.GetProperty("canCheckIn").GetBoolean()); Assert.Equal(2, json.GetProperty("nights").GetInt32());
        Assert.Equal("FrontDesk", json.GetProperty("source").GetString()); Assert.Equal("EP", json.GetProperty("boardPlan").GetString());
        Assert.Equal(10000m, json.GetProperty("subTotal").GetDecimal()); Assert.Equal(0m, json.GetProperty("taxAmount").GetDecimal());
        Assert.Equal(0, json.GetProperty("enhancements").GetArrayLength());
        await c.AssignRoom(id, w.NumericKey("DEMO-ROOM-101"));
        json = Json(Assert.IsType<JsonResult>(await c.QuickView(id)));
        Assert.True(json.GetProperty("isRoomReady").GetBoolean()); Assert.False(json.GetProperty("canCheckIn").GetBoolean());
        await c.ConfirmBooking(id);
        json = Json(Assert.IsType<JsonResult>(await c.QuickView(id)));
        Assert.Equal("Confirmed", json.GetProperty("status").GetString()); Assert.True(json.GetProperty("canCheckIn").GetBoolean());
        Assert.Equal(w.NumericKey("DEMO-ROOM-101"), json.GetProperty("assignedRoomId").GetInt32());
        w.StaffOperation(s.PropertyId, b.Id, "checkin", [], "", 0, "");
        Assert.False(Json(Assert.IsType<JsonResult>(await c.QuickView(id))).GetProperty("canCheckIn").GetBoolean());
        c = Controller(w); await c.NoShowBooking(id); Assert.NotNull(c.TempData["ErrorMessage"]); Assert.Null(c.TempData["SuccessMessage"]);
    }

    [Fact]
    public async Task EditIsAtomicValidatesCapacityAndNeverChangesFinancialSnapshot()
    {
        var w = new DemoWorkspace(new Clock()); var s = Stay(w);
        var first = w.StaffCreate(s.PropertyId, s, "DEMO-ROOM-101", true);
        var second = w.StaffCreate(s.PropertyId, s, "DEMO-ROOM-102", true);
        var model = DemoMvcMapper.ToGuestBooking(w, second); model.GuestName = "Updated fictional guest";
        var c = Controller(w); await c.EditBooking(model);
        Assert.Null(c.TempData["ErrorMessage"]); Assert.NotNull(c.TempData["SuccessMessage"]);
        Assert.Equal(model.GuestName, w.Reservations(s.PropertyId).Single(b => b.Id == second.Id).Stay.GuestName);
        model.AssignedRoomId = w.NumericKey("DEMO-ROOM-101"); c = Controller(w); await c.EditBooking(model);
        Assert.NotNull(c.TempData["ErrorMessage"]); Assert.Null(c.TempData["SuccessMessage"]);
        var unchanged = w.Reservations(s.PropertyId).Single(b => b.Id == second.Id);
        Assert.Equal("DEMO-ROOM-102", Assert.Single(unchanged.AssignedRooms)); Assert.Equal(second.Price, unchanged.Price);
        model.AssignedRoomId = w.NumericKey("DEMO-ROOM-102"); model.CheckOutDate = model.CheckOutDate.AddDays(1);
        c = Controller(w); await c.EditBooking(model); Assert.NotNull(c.TempData["ErrorMessage"]);
        model.CheckOutDate = model.CheckOutDate.AddDays(-1); model.Adults = 99;
        c = Controller(w); await c.EditBooking(model); Assert.NotNull(c.TempData["ErrorMessage"]);
        model.Adults = 1; model.BoardPlan = "AP";
        c = Controller(w); await c.EditBooking(model); Assert.NotNull(c.TempData["ErrorMessage"]);
        Assert.Equal(second.Price, w.Reservations(s.PropertyId).Single(b => b.Id == second.Id).Price);
        Assert.Throws<DemoFault>(() => w.StaffEdit("DEMO-PROPERTY-2", first.Id, s, null, "EP"));
    }

    [Fact]
    public async Task NoShowAndAlternateConfirmEnforceTransitionsAndReleaseCapacity()
    {
        var clock = new Clock(); var w = new DemoWorkspace(clock); var s = Stay(w);
        var b = w.StaffCreate(s.PropertyId, s, "DEMO-ROOM-101", false); var id = w.NumericKey(b.Id);
        var c = Controller(w); await c.UpdateStatus(id, "Confirmed"); Assert.Null(c.TempData["ErrorMessage"]);
        c = Controller(w); await c.NoShowBooking(id); Assert.NotNull(c.TempData["SuccessMessage"]);
        Assert.Equal("No-show", w.Reservations(s.PropertyId).Single().Status); Assert.Equal(2, w.Availability(s));
        c = Controller(w); await c.ConfirmBooking(id); Assert.NotNull(c.TempData["ErrorMessage"]); Assert.Null(c.TempData["SuccessMessage"]);
        var future = w.StaffCreate(s.PropertyId, s with { CheckIn = s.CheckIn.AddDays(1), CheckOut = s.CheckOut.AddDays(1) }, null, true);
        c = Controller(w); await c.NoShowBooking(w.NumericKey(future.Id)); Assert.NotNull(c.TempData["ErrorMessage"]);
        c = Controller(w); await c.UpdateStatus(w.NumericKey(future.Id), "Checked out"); Assert.NotNull(c.TempData["ErrorMessage"]);
        c = Controller(w); await c.CancelBooking(w.NumericKey(future.Id), ""); Assert.NotNull(c.TempData["ErrorMessage"]);
        Assert.Equal("Confirmed", w.Reservations(s.PropertyId).Single(x => x.Id == future.Id).Status);
    }

    [Fact]
    public async Task CrossPropertyAndUnsupportedAmendmentActionsFailWithoutEf()
    {
        var w = new DemoWorkspace(new Clock()); var s = Stay(w);
        var other = w.StaffCreate("DEMO-PROPERTY-2", s with { PropertyId = "DEMO-PROPERTY-2", CategoryId = "DEMO-CATEGORY-2" }, null, false);
        var id = w.NumericKey(other.Id); var c = Controller(w);
        Assert.IsType<NotFoundResult>(await c.QuickView(id)); Assert.IsType<NotFoundResult>(await c.ConfirmBooking(id));
        Assert.IsType<NotFoundResult>(await c.NoShowBooking(id)); Assert.IsType<NotFoundResult>(await c.EditBooking(new GuestBooking { Id = id }));
        var b = w.StaffCreate(s.PropertyId, s, null, true);
        var result = Assert.IsType<ObjectResult>(await c.AmendmentQuote(w.NumericKey(b.Id))); Assert.Equal(409, result.StatusCode);
    }

    [Fact]
    public void FutureExpiredUnassignedUnpaidAndOccupiedRoomsAreNotEligible()
    {
        var clock = new Clock(); var w = new DemoWorkspace(clock); var s = Stay(w);
        var unpaid = w.Submit("customer", w.Hold("customer", w.Quote("customer", s).Id, Guid.NewGuid().ToString()).Id, "Simulated online");
        Assert.False(w.CheckInEligibility(s.PropertyId, unpaid.Id).CanCheckIn);
        Assert.Throws<DemoFault>(() => w.StaffOperation(s.PropertyId, unpaid.Id, "confirm", [], "", 0, ""));
        clock.Now = clock.Now.AddMinutes(11); Assert.False(w.CheckInEligibility(s.PropertyId, unpaid.Id).CanCheckIn);
        var resident = w.StaffCreate(s.PropertyId, s with { CheckOut = s.CheckIn.AddDays(1) }, "DEMO-ROOM-101", true);
        var future = w.StaffCreate(s.PropertyId, s with { CheckIn = s.CheckIn.AddDays(1) }, "DEMO-ROOM-101", true);
        Assert.False(w.CheckInEligibility(s.PropertyId, future.Id).CanCheckIn);
        w.StaffOperation(s.PropertyId, resident.Id, "checkin", [], "", 0, ""); clock.Now = clock.Now.AddDays(1);
        var eligibility = w.CheckInEligibility(s.PropertyId, future.Id);
        Assert.False(eligibility.IsRoomReady); Assert.False(eligibility.CanCheckIn);
        Assert.Throws<DemoFault>(() => w.StaffOperation(s.PropertyId, future.Id, "checkin", [], "", 0, ""));
    }
}
