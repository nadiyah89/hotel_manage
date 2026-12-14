using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace SharannOS.Tests;

public class DemoStaffReservationCreationTests
{
    private static DemoStayInput Stay(DemoWorkspace workspace) => new("DEMO-PROPERTY-1", "DEMO-CATEGORY-1",
        workspace.Today(), workspace.Today().AddDays(2), 1, 1, 0, "Fictional guest", "9999999999");
    private sealed class TempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
    private static GuestBookingsController Controller(DemoWorkspace w)
    {
        var c = new GuestBookingsController(tenantContext: new DemoTenantContext(), demo: w);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        c.TempData = new TempDataDictionary(c.HttpContext, new TempDataProvider());
        return c;
    }
    [Theory]
    [InlineData("Pending")]
    [InlineData("Confirmed")]
    public async Task RazorCreationWithRoomUsesSharedWorkspaceWithoutEf(string status)
    {
        var w = new DemoWorkspace(); var c = Controller(w); var stay = Stay(w);
        var model = new GuestBooking { GuestName = stay.GuestName, MobileNo = stay.Phone, Status = status,
            Source = ReservationSource.FrontDesk, AssignedRoomId = w.NumericKey("DEMO-ROOM-101"), Adults = 1,
            CheckInDate = stay.CheckIn.ToDateTime(TimeOnly.MinValue), CheckOutDate = stay.CheckOut.ToDateTime(TimeOnly.MinValue) };
        Assert.IsType<RedirectToActionResult>(await c.CreateBooking(model));
        Assert.Null(c.TempData["ErrorMessage"]); Assert.NotNull(c.TempData["SuccessMessage"]);
        var b = Assert.Single(w.Reservations(DemoSessions.StaffProperty));
        Assert.Equal(status, b.Status); Assert.Equal("DEMO-ROOM-101", Assert.Single(b.AssignedRooms));
        Assert.Equal(b.Price.Total, b.Balance);
        var failed = Controller(w);
        await failed.CreateBooking(model);
        Assert.NotNull(failed.TempData["ErrorMessage"]); Assert.Null(failed.TempData["SuccessMessage"]);
        Assert.Single(w.Reservations(DemoSessions.StaffProperty));
    }
    [Fact]
    public async Task ConcurrentAllocationHasOneWinnerAndFailureLeavesNoReservation()
    {
        var w = new DemoWorkspace(); var stay = Stay(w);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => {
            try { return w.StaffCreate(stay.PropertyId, stay, "DEMO-ROOM-101", true); }
            catch (DemoFault) { return null; }
        })));
        Assert.Single(results.Where(x => x != null)); Assert.Single(w.Reservations(stay.PropertyId));
        Assert.Throws<DemoFault>(() => w.StaffCreate(stay.PropertyId, stay, "DEMO-ROOM-201", true));
        Assert.Single(w.Reservations(stay.PropertyId));
        var customer = w.Submit("customer", w.Hold("customer", w.Quote("customer", stay).Id, Guid.NewGuid().ToString()).Id, "Pay at Hotel");
        Assert.Throws<DemoFault>(() => w.StaffOperation(stay.PropertyId, customer.Id, "assign", ["DEMO-ROOM-101"], "", 0, ""));
        Assert.Empty(w.Owned("customer", customer.Id).AssignedRooms);
        Assert.Equal("DEMO-ROOM-102", Assert.Single(w.StaffOperation(stay.PropertyId, customer.Id, "assign", ["DEMO-ROOM-102"], "", 0, "").AssignedRooms));
        Assert.Throws<DemoFault>(() => w.StaffCreate(stay.PropertyId, stay, null, false));
        Assert.Equal(2, w.Reservations(stay.PropertyId).Length);
    }
    [Fact]
    public async Task UnassignedCreationIsSupportedAndUnknownRoomFailsClosed()
    {
        var w = new DemoWorkspace(); var stay = Stay(w); var c = Controller(w);
        var model = new GuestBooking { GuestName = stay.GuestName, MobileNo = stay.Phone, Status = "Pending",
            Source = ReservationSource.FrontDesk, AssignedRoomId = int.MaxValue, Adults = 1,
            CheckInDate = stay.CheckIn.ToDateTime(TimeOnly.MinValue), CheckOutDate = stay.CheckOut.ToDateTime(TimeOnly.MinValue) };
        await c.CreateBooking(model); Assert.NotNull(c.TempData["ErrorMessage"]); Assert.Empty(w.Reservations(stay.PropertyId));
        model.AssignedRoomId = null; c = Controller(w); await c.CreateBooking(model);
        Assert.Null(c.TempData["ErrorMessage"]); Assert.Empty(Assert.Single(w.Reservations(stay.PropertyId)).AssignedRooms);
    }
}
