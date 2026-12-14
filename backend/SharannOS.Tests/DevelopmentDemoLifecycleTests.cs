using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Security;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public class DevelopmentDemoLifecycleTests
{
    [Fact]
    public async Task LegacyReviewRejectsInvalidModelBeforeAnyDatabaseAccess()
    {
        var controller = new Dotnetdashboard.Controllers.BookingController(null!, null!, null!, null!, new Dotnetdashboard.Application.Tax.TaxService());
        controller.ModelState.AddModelError("Search.Adults", "Invalid occupancy");
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await controller.Review(new Dotnetdashboard.ViewModels.Booking.BookingGuestDetailsViewModel(), "[]"));
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private static DemoStayInput Stay(Clock c, int rooms = 1) => new("DEMO-PROPERTY-1", "DEMO-CATEGORY-1",
        DateOnly.FromDateTime(c.Now.UtcDateTime), DateOnly.FromDateTime(c.Now.UtcDateTime).AddDays(2), rooms, rooms, 0, "Fictional Guest", "9999999999");
    private static DemoBookingRecord Book(DemoWorkspace w, string owner, DemoStayInput stay, string method = "Pay at Hotel")
    { var q = w.Quote(owner, stay); var h = w.Hold(owner, q.Id, Guid.NewGuid().ToString()); return w.Submit(owner, h.Id, method); }

    [Fact]
    public void SimulatedQrContextRequiresOwnedCheckedInAssignedRoom()
    {
        var clock = new Clock(); var workspace = new DemoWorkspace(clock);
        var booking = Book(workspace, "customer-one", Stay(clock));
        Assert.False(workspace.QrContext("customer-one", "DEMO-HOTEL", null).InStayServicesAvailable);
        Assert.Equal(404, Assert.Throws<DemoFault>(() =>
            workspace.QrContext("customer-two", "DEMO-ROOM-101", booking.Id)).Status);
        Assert.Equal(403, Assert.Throws<DemoFault>(() =>
            workspace.QrContext("customer-one", "DEMO-ROOM-101", booking.Id)).Status);
        workspace.StaffOperation("DEMO-PROPERTY-1", booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        workspace.StaffOperation("DEMO-PROPERTY-1", booking.Id, "checkin", [], "", 0, "");
        var context = workspace.QrContext("customer-one", "DEMO-ROOM-101", booking.Id);
        Assert.True(context.InStayServicesAvailable);
        Assert.Equal(booking.Id, context.BookingId);
        Assert.Equal(404, Assert.Throws<DemoFault>(() =>
            workspace.QrContext("customer-one", "EXPIRED", booking.Id)).Status);
    }

    [Fact]
    public void AuthoritativeQuoteOwnershipAndScopedWrites()
    {
        var clock = new Clock(); var w = new DemoWorkspace(clock); var stay = Stay(clock);
        var b = Book(w, "one", stay);
        Assert.Equal(1000000, b.Price.Total); Assert.Equal(0, b.Price.Tax); Assert.Equal(b.Price.Total, b.Balance);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.Owned("two", b.Id)).Status);
        Assert.Throws<DemoFault>(() => w.Cancel("two", b.Id, "wrong owner"));
        Assert.Throws<DemoFault>(() => w.StaffOperation("DEMO-PROPERTY-2", b.Id, "assign", ["DEMO-ROOM-101"], "", 0, ""));
        Assert.Empty(w.Reservations("DEMO-PROPERTY-2")); Assert.Single(w.MyBookings("one"));
        Assert.Equal("Cancelled", w.Cancel("one", b.Id, "demo reason").Status);
        Assert.Equal(2, w.Availability(stay));
        Assert.Throws<DemoFault>(() => w.Quote("one", stay with { Children = 3 }));
        Assert.Throws<DemoFault>(() => w.Quote("one", stay with { Adults = 0 }));
        Assert.Throws<DemoFault>(() => w.Quote("one", stay with { CheckOut = stay.CheckIn }));
        Assert.Throws<DemoFault>(() => w.Quote("one", stay with { Phone = "bad" }));
        Assert.Throws<DemoFault>(() => w.Quote("one", stay with { CategoryId = "DEMO-CATEGORY-2" }));
        var copy = w.Properties(); copy[0].Rooms[0].RoomIds[0] = "tampered";
        Assert.Equal("DEMO-ROOM-101", w.Properties()[0].Rooms[0].RoomIds[0]);
    }
    [Fact]
    public void HoldsExpireHaveStableIdempotencyAndFinalValidation()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var q = w.Quote("one", stay); var key = Guid.NewGuid().ToString(); var h = w.Hold("one", q.Id, key);
        Assert.Equal(h, w.Hold("one", q.Id, key));
        Assert.Throws<DemoFault>(() => w.Hold("two", q.Id, Guid.NewGuid().ToString()));
        var other = w.Quote("one", stay);
        Assert.Throws<DemoFault>(() => w.Hold("one", other.Id, key));
        var b = w.Submit("one", h.Id, "Pay at Hotel");
        Assert.Equal(b.Id, w.Submit("one", h.Id, "Pay at Hotel").Id);
        Assert.Throws<DemoFault>(() => w.Submit("one", h.Id, "Simulated online"));
        Assert.Equal(1, w.Availability(stay));
        Assert.Equal(2, w.Availability(stay with { CheckIn = stay.CheckOut, CheckOut = stay.CheckOut.AddDays(1) }));
        var h2 = w.Hold("two", w.Quote("two", stay).Id, Guid.NewGuid().ToString());
        c.Now = c.Now.AddMinutes(11);
        Assert.Throws<DemoFault>(() => w.Submit("two", h2.Id, "Pay at Hotel"));
        Assert.Equal(1, w.Availability(stay));
        c.Now = c.Now.AddDays(1);
        Assert.Equal(b.Id, w.Submit("one", h.Id, "Pay at Hotel").Id);
        Assert.Empty(new DemoWorkspace(c).MyBookings("one"));
    }
    [Fact]
    public async Task MultiNightLastRoomRaceHasOneWinner()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        Book(w, "first", stay);
        var a = w.Quote("a", stay); var b = w.Quote("b", stay);
        var tasks = new[] { a, b }.Select(q => Task.Run(() => {
            try { return w.Hold(q.Customer, q.Id, Guid.NewGuid().ToString()).Id; }
            catch (DemoFault e) when (e.Status == 409) { return null; }
        }));
        var results = await Task.WhenAll(tasks); Assert.Single(results.Where(x => x != null));
        Assert.Equal(0, w.Availability(stay));
    }
    [Fact]
    public void OnlineFailureRetrySuccessAndFolioCheckoutAreDemoOnlyAndIdempotent()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var b = Book(w, "one", stay, "Simulated online");
        Assert.Equal("Pending", b.Status);
        Assert.Equal("Failed", w.Simulate("one", b.Id, "failure").Payment);
        Assert.Equal("Ready", w.Simulate("one", b.Id, "retry").Payment);
        Assert.Equal("Confirmed", w.Simulate("one", b.Id, "success").Status);
        Assert.Single(w.Simulate("one", b.Id, "success").Payments);
        Assert.Throws<DemoFault>(() => w.Simulate("one", b.Id, "failure"));
        w.StaffOperation(stay.PropertyId, b.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        Assert.Equal("Checked in", w.StaffOperation(stay.PropertyId, b.Id, "checkin", [], "", 0, "").Status);
        Assert.Equal("Checked out", w.StaffOperation(stay.PropertyId, b.Id, "checkout", [], "", 0, "").Status);
        Assert.Equal("Checked out", w.Owned("one", b.Id).Status);
        var p = Book(w, "two", stay);
        w.StaffOperation(stay.PropertyId, p.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        Assert.False(w.CheckInEligibility(stay.PropertyId, p.Id).CanCheckIn);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Cleaning", null);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Inspected", null);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Ready", null);
        w.StaffOperation(stay.PropertyId, p.Id, "checkin", [], "", 0, "");
        Assert.Throws<DemoFault>(() => w.StaffOperation(stay.PropertyId, p.Id, "checkout", [], "", 0, ""));
        var key = Guid.NewGuid().ToString();
        w.StaffOperation(stay.PropertyId, p.Id, "payment", [], key, p.Price.Total, "Demo cash simulation");
        Assert.Single(w.StaffOperation(stay.PropertyId, p.Id, "payment", [], key, p.Price.Total, "Demo cash simulation").Payments);
        Assert.Equal("Checked out", w.StaffOperation(stay.PropertyId, p.Id, "checkout", [], "", 0, "").Status);
    }
    [Theory]
    [InlineData("FrontDesk")]
    [InlineData("Accounts")]
    [InlineData("SharannOSSuperAdmin")]
    public void DemoRoleCannotExpandApprovedPermissions(string role)
    {
        var s = new DemoSessions(TimeProvider.System); var session = s.LoginStaff(s.StaffAccessCodes[role]);
        var denied = role == "FrontDesk" ? HotelPermissions.RefundReview : role == "Accounts" ? HotelPermissions.ReservationsManage : HotelPermissions.StaysManage;
        Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(session, denied));
        if (role == "Accounts") DemoSessions.AuthorizeStaff(session, HotelPermissions.FinanceRead);
    }
    [Fact]
    public void ConfiguredCancellationCanBeDisabledWithoutChangingProductionPolicy()
    {
        var c = new Clock(); var w = new DemoWorkspace(c, new DemoScenarioOptions(false));
        var b = Book(w, "one", Stay(c));
        Assert.Contains("disabled", b.CancellationTerms);
        Assert.Throws<DemoFault>(() => w.Cancel("one", b.Id, "demo request"));
        Assert.Equal("Confirmed", w.Owned("one", b.Id).Status);
    }
    [Fact]
    public async Task OneRunningHttpHostSharesCustomerStaffManagerAndAccountsStateWithoutDatabase()
    {
        var builder = WebApplication.CreateSlimBuilder();
        DevelopmentDemoHost.AddServices(builder.Services);
        await using var app = builder.Build(); DevelopmentDemoHost.Configure(app);
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            using var customer = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var session = await (await customer.PostAsJsonAsync("/demo/api/session", new DemoSessionInput("Fictional HTTP guest"))).Content.ReadFromJsonAsync<DemoSessionResponse>();
            customer.DefaultRequestHeaders.Authorization = new("Bearer", session!.Token);
            var today = app.Services.GetRequiredService<DemoWorkspace>().Today();
            var stay = new DemoStayInput("DEMO-PROPERTY-1", "DEMO-CATEGORY-1", today, today.AddDays(1), 1, 1, 0, "HTTP demo", "9999999999");
            var q = await (await customer.PostAsJsonAsync("/demo/api/quotes", stay)).Content.ReadFromJsonAsync<DemoQuoteRecord>();
            var h = await (await customer.PostAsJsonAsync("/demo/api/holds", new DemoHoldInput(q!.Id, Guid.NewGuid().ToString()))).Content.ReadFromJsonAsync<DemoHoldRecord>();
            var b = await (await customer.PostAsJsonAsync("/demo/api/bookings", new { holdId = h!.Id, paymentMethod = "Pay at Hotel", total = 1, tax = 999, status = "Checked out", customer = "attacker" })).Content.ReadFromJsonAsync<DemoBookingRecord>();
            Assert.Equal(q.Price.Total, b!.Price.Total); Assert.Equal("Confirmed", b.Status); Assert.NotEqual("attacker", b.Customer);
            var sessions = app.Services.GetRequiredService<DemoSessions>();
            using (var originClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = customer.BaseAddress })
            {
                var page = await originClient.GetAsync("/demo/front-desk/login");
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                Assert.Equal("same-origin", Assert.Single(page.Headers.GetValues("Referrer-Policy")));
                Assert.Contains("<form method='post'>", await page.Content.ReadAsStringAsync());
                var expected = customer.BaseAddress!.GetLeftPart(UriPartial.Authority);
                foreach (var origin in new string?[] { null, "", "null", "*", "https://example.invalid", expected.Replace("127.0.0.1", "localhost"), expected.Replace("http://", "https://"), expected + "0", expected + ", " + expected })
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, "/demo/front-desk/login");
                    request.Content = new FormUrlEncodedContent(new Dictionary<string,string> { { "code", sessions.StaffAccessCodes["FrontDesk"] } });
                    if (origin != null) request.Headers.TryAddWithoutValidation("Origin", origin);
                    using var response = await originClient.SendAsync(request);
                    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                    Assert.Contains("\"code\":\"origin\"", await response.Content.ReadAsStringAsync());
                    Assert.False(response.Headers.Contains("Set-Cookie"));
                }
            }
            async Task<HttpClient> Login(string role)
            {
                var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new() }) { BaseAddress = customer.BaseAddress };
                client.DefaultRequestHeaders.Add("Origin", customer.BaseAddress!.GetLeftPart(UriPartial.Authority));
                var response = await client.PostAsync("/demo/front-desk/login", new FormUrlEncodedContent(new Dictionary<string,string>{{"code",sessions.StaffAccessCodes[role]}}));
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode); return client;
            }
            using var staff = await Login("FrontDesk");
            var detailPath = "/demo/front-desk/reservations/" + b!.Id;
            var detail = await staff.GetStringAsync(detailPath); Assert.Contains(b.Id, detail);
            var csrf = Regex.Match(detail, "name='csrf' value='([^']+)'").Groups[1].Value;
            async Task Post(string operation, params (string, string)[] fields)
            {
                var values = new List<KeyValuePair<string,string>> { new("csrf",csrf), new("operation",operation) };
                values.AddRange(fields.Select(f => new KeyValuePair<string,string>(f.Item1,f.Item2)));
                Assert.Equal(HttpStatusCode.Redirect, (await staff.PostAsync(detailPath, new FormUrlEncodedContent(values))).StatusCode);
            }
            var bad = await staff.PostAsync(detailPath,new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","checkout"},{"csrf","bad"}}));
            Assert.Equal(HttpStatusCode.Forbidden,bad.StatusCode);
            await Post("assign",("rooms","DEMO-ROOM-101")); await Post("checkin");
            using var manager = await Login("HotelManager"); Assert.Contains("Checked in", await manager.GetStringAsync("/demo/hotel"));
            await Post("payment",("amount",b.Price.Total.ToString()),("key",Guid.NewGuid().ToString()),("description","Fictional demo cash"));
            await Post("checkout");
            var updated = await customer.GetFromJsonAsync<DemoBookingRecord>("/demo/api/bookings/"+b.Id); Assert.Equal("Checked out",updated!.Status);
            using var accounts = await Login("Accounts"); Assert.Contains(b.Id,await accounts.GetStringAsync("/demo/accounts"));
            Assert.Contains("NOT A VALID TAX INVOICE", await accounts.GetStringAsync(detailPath+"/invoice"));
            Assert.Equal(HttpStatusCode.Forbidden,(await accounts.GetAsync(detailPath)).StatusCode);
            using var attacker = new HttpClient { BaseAddress = customer.BaseAddress };
            Assert.Equal(HttpStatusCode.Unauthorized,(await attacker.GetAsync("/demo/api/bookings/"+b.Id)).StatusCode);
            var another = await (await attacker.PostAsJsonAsync("/demo/api/session",new DemoSessionInput("Other guest"))).Content.ReadFromJsonAsync<DemoSessionResponse>();
            attacker.DefaultRequestHeaders.Authorization = new("Bearer",another!.Token);
            Assert.Equal(HttpStatusCode.NotFound,(await attacker.GetAsync("/demo/api/bookings/"+b.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await attacker.PostAsJsonAsync("/demo/api/bookings/"+b.Id+"/cancel",new DemoActionInput("attack"))).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await customer.GetAsync("/Booking/CreateBooking")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
    private sealed record DemoSessionResponse(string Token);

    [Fact]
    public void DemoAccountsReuseIdentityButKeepSessionsAndBookingsIsolated()
    {
        var workspace = new DemoWorkspace();
        var sessions = new DemoSessions(TimeProvider.System);
        var account = workspace.RegisterCustomer("Fictional Guest", "guest@example.invalid", "9999999999", "fictional-password");
        var first = sessions.CreateCustomerAccountSession(account.CustomerId);
        var stay = new DemoStayInput("DEMO-PROPERTY-1", "DEMO-CATEGORY-1", workspace.Today(), workspace.Today().AddDays(1),
            1, 1, 0, "Fictional Guest", "9999999999");
        var quote = workspace.Quote(first.Customer, stay);
        var hold = workspace.Hold(first.Customer, quote.Id, Guid.NewGuid().ToString());
        var booking = workspace.Submit(first.Customer, hold.Id, "Pay at Hotel");
        sessions.Revoke(first.Token);
        Assert.Equal(401, Assert.Throws<DemoFault>(() => sessions.Require(first.Token, false)).Status);
        var signedIn = workspace.LoginCustomer("GUEST@example.invalid", "fictional-password");
        var second = sessions.CreateCustomerAccountSession(signedIn.CustomerId);
        Assert.Equal(booking.Id, Assert.Single(workspace.MyBookings(second.Customer)).Id);
        Assert.Equal(401, Assert.Throws<DemoFault>(() => workspace.LoginCustomer("guest@example.invalid", "wrong-password")).Status);
        var other = workspace.RegisterCustomer("Other Guest", "other@example.invalid", "8888888888", "fictional-password");
        Assert.Equal(404, Assert.Throws<DemoFault>(() => workspace.Owned(other.CustomerId, booking.Id)).Status);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => workspace.CustomerProfile("DEMO-STAFF-CREATED")).Status);
    }

    [Fact]
    public void StaffServiceChargesUpdateCustomerFolioWithBackendPrices()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var booking = Book(w, "owner", stay);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkin", [], "", 0, "");
        var key = Guid.NewGuid().ToString();
        var charged = w.PostServiceCharge(stay.PropertyId, booking.Id, "room-service", 2, key);
        Assert.Equal(20000, Assert.Single(charged.Charges).Amount);
        Assert.Equal(1020000, charged.Balance);
        Assert.Equal("Outstanding", charged.Payment);
        Assert.Single(w.PostServiceCharge(stay.PropertyId, booking.Id, "room-service", 2, key).Charges);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.PostServiceCharge(stay.PropertyId, booking.Id, "restaurant", 2, key)).Status);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.Owned("other", booking.Id)).Status);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.PostServiceCharge("DEMO-PROPERTY-2", booking.Id, "breakfast", 1, Guid.NewGuid().ToString())).Status);
        var note = Assert.Single(w.Notifications("owner").Where(n => n.Body.Contains("charge")));
        w.MarkNotificationRead("owner", note.Id);
        Assert.True(w.Notifications("owner").Single(n => n.Id == note.Id).IsRead);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.MarkNotificationRead("other", note.Id)).Status);
    }
    [Fact]
    public void CustomerRoomServiceKitchenDeliveryAndSettlementShareOneWorkspace()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var booking = Book(w, "owner", stay);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkin", [], "", 0, "");
        var order = w.PlaceCustomerRoomServiceOrder("owner", booking.Id, "room-service-meal", 2);
        Assert.Equal(20000, order.TotalMinor);
        Assert.Equal(18, w.Stocks(stay.PropertyId).Single(x => x.ItemCode == "room-service-meal").OnHand);
        Assert.Single(w.CustomerDiningOrders("owner")); Assert.Empty(w.CustomerDiningOrders("other"));
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.PlaceCustomerRoomServiceOrder("other", booking.Id, "room-service-meal", 1)).Status);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.AdvanceDiningOrder("DEMO-PROPERTY-2", order.Id, "Preparing")).Status);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Delivered")).Status);
        Assert.Equal("Preparing", w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Preparing").Status);
        Assert.Equal("Ready", w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Ready").Status);
        Assert.Equal("Delivered", w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Delivered").Status);
        Assert.Single(w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Delivered").History.Where(x => x.Contains("Delivered")));
        Assert.Equal(1020000, w.Owned("owner", booking.Id).Balance);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.StaffOperation(stay.PropertyId, booking.Id, "checkout", [], "", 0, "")).Status);
        w.StaffOperation(stay.PropertyId, booking.Id, "payment", [], Guid.NewGuid().ToString(), 1020000, "SIMULATED settlement");
        Assert.Equal("Checked out", w.StaffOperation(stay.PropertyId, booking.Id, "checkout", [], "", 0, "").Status);
        var sessions = new DemoSessions(c);
        DemoSessions.AuthorizeStaff(sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.KitchenChef]), HotelPermissions.DiningKdsUpdate);
        Assert.Equal(403, Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(
            sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.KitchenChef]), HotelPermissions.DiningOrderDeliver)).Status);
    }
    [Fact]
    public void ExistingFoodOrdersFolioBillingIsScopedAndIdempotent()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var booking = Book(w, "owner", stay);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkin", [], "", 0, "");
        var order = w.PlaceCustomerRoomServiceOrder("owner", booking.Id, "room-service-meal", 1);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.BillDiningOrderToFolio("DEMO-PROPERTY-2", order.Id)).Status);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.BillDiningOrderToFolio(stay.PropertyId, order.Id)).Status);
        w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Preparing");
        w.AdvanceDiningOrder(stay.PropertyId, order.Id, "Ready");
        Assert.Equal("BilledToRoom", w.BillDiningOrderToFolio(stay.PropertyId, order.Id).Status);
        Assert.Equal("BilledToRoom", w.BillDiningOrderToFolio(stay.PropertyId, order.Id).Status);
        Assert.Single(w.Owned("owner", booking.Id).Charges);
        Assert.Equal(1010000, w.Owned("owner", booking.Id).Balance);
    }
    [Fact]
    public void DemoHousekeepingTurnoverControlsNextCheckInReadiness()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var first = Book(w, "first", stay);
        w.StaffOperation(stay.PropertyId, first.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, first.Id, "checkin", [], "", 0, "");
        w.StaffOperation(stay.PropertyId, first.Id, "payment", [], Guid.NewGuid().ToString(), first.Balance, "SIMULATED payment");
        w.StaffOperation(stay.PropertyId, first.Id, "checkout", [], "", 0, "");
        Assert.Equal("Dirty", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-101").Status);
        var second = Book(w, "second", stay);
        w.StaffOperation(stay.PropertyId, second.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        Assert.False(w.CheckInEligibility(stay.PropertyId, second.Id).CanCheckIn);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Ready", null)).Status);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Cleaning", null);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Inspected", null);
        w.TransitionRoomState(stay.PropertyId, "DEMO-ROOM-101", "Ready", null);
        Assert.True(w.CheckInEligibility(stay.PropertyId, second.Id).CanCheckIn);
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.TransitionRoomState("DEMO-PROPERTY-2", "DEMO-ROOM-101", "Cleaning", null)).Status);
        var sessions = new DemoSessions(c);
        DemoSessions.AuthorizeStaff(sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Housekeeping]), HotelPermissions.HousekeepingWork);
        Assert.Equal(403, Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(
            sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Housekeeping]), HotelPermissions.HousekeepingInspect)).Status);
    }
    [Fact]
    public void ExistingHousekeepingTaskRosterSharesRoomAndMaintenanceState()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var booking = Book(w, "owner", stay);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkin", [], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "payment", [], Guid.NewGuid().ToString(), booking.Balance, "SIMULATED payment");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkout", [], "", 0, "");
        var cleaning = w.CreateHousekeepingTask(stay.PropertyId, "DEMO-ROOM-101", HousekeepingTaskType.CheckOutCleaning,
            HousekeepingPriority.Normal, "Turnover");
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.AssignHousekeepingTask("DEMO-PROPERTY-2", cleaning.Id, "Attendant")).Status);
        w.AssignHousekeepingTask(stay.PropertyId, cleaning.Id, "Attendant");
        w.CompleteHousekeepingTask(stay.PropertyId, cleaning.Id, "Cleaned");
        Assert.Equal("Inspected", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-101").Status);
        w.InspectHousekeepingTask(stay.PropertyId, cleaning.Id, true, "Passed", "HotelManager");
        Assert.Equal("Ready", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-101").Status);
        var repair = w.CreateHousekeepingTask(stay.PropertyId, "DEMO-ROOM-102", HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Fictional repair");
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.CompleteHousekeepingTask(stay.PropertyId, repair.Id, null)).Status);
        w.ReviewHousekeepingMaintenance(stay.PropertyId, repair.Id, true);
        Assert.Equal("Blocked", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-102").Status);
        Assert.Equal(1, w.Availability(stay));
        w.CompleteHousekeepingTask(stay.PropertyId, repair.Id, "Repair done");
        Assert.Equal("Resolved", Assert.Single(w.WorkOrders(stay.PropertyId)).Status);
    }
    [Fact]
    public void DemoMaintenanceApprovalBlocksInventoryUntilReleaseAndCleaning()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var order = w.OpenWorkOrder(stay.PropertyId, "DEMO-ROOM-102", "Fictional repair");
        Assert.Equal(2, w.Availability(stay));
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.TransitionWorkOrder("DEMO-PROPERTY-2", order.Id, "Approved")).Status);
        w.TransitionWorkOrder(stay.PropertyId, order.Id, "Approved");
        Assert.Equal("Blocked", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-102").Status);
        Assert.Equal(1, w.Availability(stay));
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.OpenWorkOrder(stay.PropertyId, "DEMO-ROOM-102", "duplicate")).Status);
        w.TransitionWorkOrder(stay.PropertyId, order.Id, "Resolved");
        w.TransitionWorkOrder(stay.PropertyId, order.Id, "Released");
        Assert.Equal("Dirty", w.RoomStates(stay.PropertyId).Single(r => r.RoomId == "DEMO-ROOM-102").Status);
        Assert.Equal(2, w.Availability(stay));
        var sessions = new DemoSessions(c);
        DemoSessions.AuthorizeStaff(sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Maintenance]), HotelPermissions.MaintenanceWork);
        Assert.Equal(403, Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(
            sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Maintenance]), HotelPermissions.MaintenanceApprove)).Status);
    }
    [Fact]
    public void ExistingInventoryCalendarUsesBookingHoldAndMaintenanceWorkspaceState()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var initial = Assert.Single(w.InventoryDays(stay.PropertyId, stay.CategoryId, stay.CheckIn, 1));
        Assert.Equal(2, initial.PhysicalRooms);
        Assert.Equal(2, initial.AvailableRooms);
        var booking = Book(w, "owner", stay);
        Assert.Equal(1, Assert.Single(w.InventoryDays(stay.PropertyId, stay.CategoryId, stay.CheckIn, 1)).Reservations);
        var hold = w.Hold("other", w.Quote("other", stay).Id, Guid.NewGuid().ToString());
        Assert.Equal(1, Assert.Single(w.InventoryDays(stay.PropertyId, stay.CategoryId, stay.CheckIn, 1)).Holds);
        w.ReleaseHold("other", hold.Id);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        var work = w.OpenWorkOrder(stay.PropertyId, "DEMO-ROOM-102", "Fictional repair");
        w.TransitionWorkOrder(stay.PropertyId, work.Id, "Approved");
        var blocked = Assert.Single(w.InventoryDays(stay.PropertyId, stay.CategoryId, stay.CheckIn, 1));
        Assert.Equal(1, blocked.MaintenanceBlocks);
        Assert.Equal(0, blocked.AvailableRooms);
        Assert.Equal(0, w.Availability(stay));
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.InventoryDays("DEMO-PROPERTY-2", stay.CategoryId, stay.CheckIn, 1)).Status);
    }
    [Fact]
    public void DemoStoresReceiptsAreScopedIdempotentAndSupplyDining()
    {
        var w = new DemoWorkspace();
        var key = Guid.NewGuid().ToString();
        var receipt = w.Restock("DEMO-PROPERTY-1", "room-service-meal", 4, "Fictional supplier", key);
        Assert.Equal(24, w.Stocks("DEMO-PROPERTY-1").Single(x => x.ItemCode == "room-service-meal").OnHand);
        Assert.Equal(receipt.Id, w.Restock("DEMO-PROPERTY-1", "room-service-meal", 4, "Fictional supplier", key).Id);
        Assert.Equal(24, w.Stocks("DEMO-PROPERTY-1").Single(x => x.ItemCode == "room-service-meal").OnHand);
        Assert.Equal(20, w.Stocks("DEMO-PROPERTY-2").Single(x => x.ItemCode == "room-service-meal").OnHand);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.Restock("DEMO-PROPERTY-1", "room-service-meal", 5, "Fictional supplier", key)).Status);
        var sessions = new DemoSessions(TimeProvider.System);
        DemoSessions.AuthorizeStaff(sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Accounts]), HotelPermissions.PurchasesManage);
        Assert.Equal(403, Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(
            sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.FrontDesk]), HotelPermissions.PurchasesManage)).Status);
    }
    [Fact]
    public void DemoGuestRequestsStayOwnedAndPropertyScoped()
    {
        var c = new Clock(); var w = new DemoWorkspace(c); var stay = Stay(c);
        var booking = Book(w, "owner", stay);
        Assert.Equal(409, Assert.Throws<DemoFault>(() => w.PlaceGuestRequest("owner", booking.Id, "Extra pillow")).Status);
        w.StaffOperation(stay.PropertyId, booking.Id, "assign", ["DEMO-ROOM-101"], "", 0, "");
        w.StaffOperation(stay.PropertyId, booking.Id, "checkin", [], "", 0, "");
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.PlaceGuestRequest("other", booking.Id, "Extra pillow")).Status);
        var request = w.PlaceGuestRequest("owner", booking.Id, "Extra pillow");
        var engineering = w.PlaceGuestRequest("owner", booking.Id, "Fictional repair", GuestRequestCategory.Maintenance);
        Assert.Equal("Engineering", engineering.Department);
        Assert.Equal("Maintenance", engineering.Category);
        Assert.Equal(400, Assert.Throws<DemoFault>(() => w.PlaceGuestRequest("owner", booking.Id, "Invalid", "UnknownCategory")).Status);
        Assert.Equal(2, w.CustomerGuestRequests("owner").Length);
        Assert.Empty(w.CustomerGuestRequests("other"));
        Assert.Empty(w.StaffGuestRequests("DEMO-PROPERTY-2"));
        Assert.Equal(404, Assert.Throws<DemoFault>(() => w.AdvanceGuestRequest("DEMO-PROPERTY-2", request.Id, "In progress")).Status);
        Assert.Equal("In progress", w.AdvanceGuestRequest(stay.PropertyId, request.Id, "In progress").Status);
        Assert.Equal("Completed", w.AdvanceGuestRequest(stay.PropertyId, request.Id, "Completed").Status);
        var sessions = new DemoSessions(c);
        DemoSessions.AuthorizeStaff(sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.Concierge]), HotelPermissions.GuestServicesWork);
        Assert.Equal(403, Assert.Throws<DemoFault>(() => DemoSessions.AuthorizeStaff(
            sessions.LoginStaff(sessions.StaffAccessCodes[HotelRoles.KitchenChef]), HotelPermissions.GuestServicesWork)).Status);
    }
}
