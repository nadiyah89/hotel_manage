using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoSessionInput(string DisplayName);
public sealed record DemoAccountInput(string DisplayName, string Email, string Phone, string Password);
public sealed record DemoLoginInput(string Email, string Password);
public sealed record DemoProfileInput(string DisplayName, string Email, string Phone);
public sealed record DemoDiningInput(string BookingId, string ItemCode, int Quantity);
public sealed record DemoGuestRequestInput(string BookingId, string Description,
    string Category = Dotnetdashboard.Domain.Operations.GuestRequestCategory.Other);
public sealed record DemoHoldInput(string QuoteId, string RequestKey);
public sealed record DemoSubmitInput(string HoldId, string PaymentMethod);
public sealed record DemoActionInput(string Value);
public static class DemoEndpoints
{
    private const string Cookie = "SharannOS.DevelopmentDemo.Staff";
    private static DemoSession Customer(HttpContext c, DemoSessions s) => s.Require(
        c.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.Ordinal) ? c.Request.Headers.Authorization.ToString()[7..] : null, false);
    private static DemoSession Staff(HttpContext c, DemoSessions s, string permission)
    {
        var session = s.Require(c.Request.Cookies[Cookie], true);
        DemoSessions.AuthorizeStaff(session, permission); return session;
    }
    private static bool Can(DemoSession session, string permission)
    {
        try { DemoSessions.AuthorizeStaff(session, permission); return true; }
        catch (DemoFault) { return false; }
    }
    public static void Map(WebApplication app)
    {
        app.MapPost("/demo/api/session", (DemoSessionInput input, DemoSessions sessions) =>
        {
            var s = sessions.CreateCustomer(input.DisplayName);
            return Results.Json(new { token = s.Token, customer = s.Customer, expires = s.Expires, label = "DEMO CUSTOMER SESSION — NOT PRODUCTION AUTHENTICATION" });
        }).RequireRateLimiting("demo-session");
        app.MapPost("/demo/api/accounts", (DemoAccountInput input, DemoWorkspace state, DemoSessions sessions) =>
        {
            var profile = state.RegisterCustomer(input.DisplayName, input.Email, input.Phone, input.Password);
            var session = sessions.CreateCustomerAccountSession(profile.CustomerId);
            return Results.Json(new { token = session.Token, customer = session.Customer, expires = session.Expires, profile,
                label = "DEMO ACCOUNT — PROCESS MEMORY ONLY; NOT VERIFIED IDENTITY" });
        }).RequireRateLimiting("demo-session");
        app.MapPost("/demo/api/accounts/login", (DemoLoginInput input, DemoWorkspace state, DemoSessions sessions) =>
        {
            var profile = state.LoginCustomer(input.Email, input.Password);
            var session = sessions.CreateCustomerAccountSession(profile.CustomerId);
            return Results.Json(new { token = session.Token, customer = session.Customer, expires = session.Expires, profile,
                label = "DEMO ACCOUNT — PROCESS MEMORY ONLY; NOT VERIFIED IDENTITY" });
        }).RequireRateLimiting("demo-session");
        app.MapGet("/demo/api/profile", (HttpContext c, DemoSessions sessions, DemoWorkspace state) =>
            Results.Json(state.CustomerProfile(Customer(c, sessions).Customer)));
        app.MapPut("/demo/api/profile", (HttpContext c, DemoProfileInput input, DemoSessions sessions, DemoWorkspace state) =>
            Results.Json(state.UpdateCustomerProfile(Customer(c, sessions).Customer, input.DisplayName, input.Email, input.Phone)));
        app.MapDelete("/demo/api/session", (HttpContext c, DemoSessions s) => { s.Revoke(Customer(c, s).Token); return Results.NoContent(); });
        app.MapGet("/demo/api/properties", (IDemoBookingLifecycle state, DemoScenarioOptions rules) => Results.Json(new { items = state.Properties(), businessDate = state.Today(), cancellationTerms = rules.CancellationTerms, label = "ILLUSTRATIVE DEMO PROPERTIES" }));
        app.MapGet("/demo/api/qr/context", (HttpContext c, DemoSessions sessions, DemoWorkspace state,
            string code, string? bookingId) => Results.Json(state.QrContext(Customer(c, sessions).Customer, code, bookingId)));
        app.MapPost("/demo/api/availability", (DemoStayInput input, IDemoBookingLifecycle state) => Results.Json(new { available = state.Availability(input) }));
        app.MapPost("/demo/api/quotes", (HttpContext c, DemoStayInput input, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Quote(Customer(c, s).Customer, input)));
        app.MapPost("/demo/api/holds", (HttpContext c, DemoHoldInput input, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Hold(Customer(c, s).Customer, input.QuoteId, input.RequestKey)));
        app.MapPost("/demo/api/holds/{id}/release", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) => { state.ReleaseHold(Customer(c, s).Customer, id); return Results.NoContent(); });
        app.MapPost("/demo/api/bookings", (HttpContext c, DemoSubmitInput input, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Submit(Customer(c, s).Customer, input.HoldId, input.PaymentMethod)));
        app.MapGet("/demo/api/bookings", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(new { items = state.MyBookings(Customer(c, s).Customer) }));
        app.MapGet("/demo/api/bookings/{id}", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Owned(Customer(c, s).Customer, id)));
        app.MapGet("/demo/api/bookings/{id}/stay", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var b = state.Owned(Customer(c, s).Customer, id);
            return Results.Json(new { bookingId = b.Id, status = b.Status, assignedRooms = b.AssignedRooms,
                checkedIn = b.Status is "Checked in" or "Checked out", checkedOut = b.Status == "Checked out", label = b.Label });
        });
        app.MapGet("/demo/api/bookings/{id}/folio", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var b = state.Owned(Customer(c, s).Customer, id);
            return Results.Json(new { bookingId = b.Id, currency = "INR", roomSubtotalMinor = b.Price.Subtotal,
                roomTaxMinor = b.Price.Tax, charges = b.Charges, payments = b.Payments,
                totalMinor = b.Price.Total + b.Charges.Sum(x => x.Amount), paidMinor = b.Payments.Sum(x => x.Amount),
                balanceMinor = b.Balance, label = "DEMO FOLIO — SIMULATED PAYMENTS ONLY" });
        });
        app.MapGet("/demo/api/bookings/{id}/documents", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var b = state.Owned(Customer(c, s).Customer, id);
            return Results.Json(new { items = new[] { new { id = "DEMO-INV-" + b.Id, bookingId = b.Id,
                type = "Demo invoice preview", label = "DEMO INVOICE — NOT A VALID TAX INVOICE",
                totalMinor = b.Price.Total + b.Charges.Sum(x => x.Amount), paidMinor = b.Payments.Sum(x => x.Amount), balanceMinor = b.Balance } } });
        });
        app.MapGet("/demo/api/notifications", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var customer = Customer(c, s).Customer;
            return Results.Json(new { items = state.Notifications(customer) });
        });
        app.MapPost("/demo/api/notifications/{id}/read", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        { state.MarkNotificationRead(Customer(c, s).Customer, id); return Results.NoContent(); });
        app.MapPost("/demo/api/bookings/{id}/cancel", (HttpContext c, string id, DemoActionInput input, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Cancel(Customer(c, s).Customer, id, input.Value)));
        app.MapPost("/demo/api/bookings/{id}/simulation", (HttpContext c, string id, DemoActionInput input, DemoSessions s, IDemoBookingLifecycle state) => Results.Json(state.Simulate(Customer(c, s).Customer, id, input.Value)));
        app.MapGet("/demo/api/dining/menu", (DemoWorkspace state) => Results.Json(new { items = state.DiningMenu(), label = "FIXED DEVELOPMENT DEMO MENU" }));
        app.MapGet("/demo/api/dining/orders", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
            Results.Json(new { items = state.CustomerDiningOrders(Customer(c, s).Customer) }));
        app.MapPost("/demo/api/dining/orders", (HttpContext c, DemoDiningInput input, DemoSessions s, DemoWorkspace state) =>
            Results.Json(state.PlaceCustomerRoomServiceOrder(Customer(c, s).Customer, input.BookingId, input.ItemCode, input.Quantity)));
        app.MapGet("/demo/api/guest-requests", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
            Results.Json(new { items = state.CustomerGuestRequests(Customer(c, s).Customer) }));
        app.MapPost("/demo/api/guest-requests", (HttpContext c, DemoGuestRequestInput input, DemoSessions s, DemoWorkspace state) =>
            Results.Json(state.PlaceGuestRequest(Customer(c, s).Customer, input.BookingId, input.Description, input.Category)));
        app.MapGet("/demo/front-desk/login", () => Html(Page("Demo staff sign in", "<p>Use the console code for your explicitly selected demo role. Property staff are restricted to DEMO property 1. These sessions do not authenticate to normal Identity/MVC routes.</p><form method='post'><label>Ephemeral role access code (from backend console)<input name='code' type='password' required autocomplete='off'></label><button>Sign in to demo</button></form>")));
        app.MapPost("/demo/front-desk/login", async (HttpContext c, DemoSessions sessions) =>
        {
            if (c.Request.Headers.Origin.Count != 1 ||
                !string.Equals(c.Request.Headers.Origin[0], $"{c.Request.Scheme}://{c.Request.Host}", StringComparison.Ordinal))
                throw new DemoFault(403, "origin", "Cross-origin staff login rejected.");
            var form = await c.Request.ReadFormAsync();
            var session = sessions.LoginStaff(form["code"].ToString());
            c.Response.Cookies.Append(Cookie, session.Token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = c.Request.IsHttps, Path = "/demo", IsEssential = true });
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "DEMO-STAFF-" + session.Role),
                new Claim(DemoSessions.SessionClaim, session.Token),
                new Claim(ClaimTypes.Name, "Demo " + session.Role),
                new Claim(ClaimTypes.Role, session.Role)
            ], IdentityConstants.ApplicationScheme));
            await c.SignInAsync(IdentityConstants.ApplicationScheme, principal);
            return Results.Redirect(session.Role switch
            {
                HotelRoles.SharannOSSuperAdmin => "/demo/platform",
                HotelRoles.OrganizationAdmin => "/demo/organization",
                HotelRoles.HotelManager => "/Dashboard",
                HotelRoles.Accounts => "/Finance",
                HotelRoles.KitchenChef => "/demo/kitchen",
                HotelRoles.FnbService => "/demo/dining",
                HotelRoles.Housekeeping => "/demo/housekeeping",
                HotelRoles.Maintenance => "/demo/maintenance",
                HotelRoles.Concierge => "/demo/guest-services",
                _ => "/GuestBookings"
            });
        }).RequireRateLimiting("demo-session");
        app.MapGet("/demo/front-desk", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.ReservationsRead);
            var rows = state.Reservations(DemoSessions.StaffProperty);
            var body = "<h2>Reservations Command Desk</h2><p>Customer and Front Desk share this running backend. Refresh to see updates.</p><a href='/demo/front-desk'>Refresh reservations</a>" +
                "<table><thead><tr><th>Reference / Guest</th><th>Dates</th><th>Status</th><th>Payment</th></tr></thead><tbody>" +
                string.Join("", rows.Select(b => $"<tr><td><a href='/demo/front-desk/reservations/{E(b.Id)}'>{E(b.Id)}</a><br>{E(b.Stay.GuestName)}</td><td>{b.Stay.CheckIn} → {b.Stay.CheckOut}</td><td>{E(b.Status)}</td><td>{E(b.Payment)}</td></tr>")) + "</tbody></table>" +
                Form("/demo/front-desk/logout", session.Csrf, "", "Sign out of demo");
            return Html(Page("Reservations", body));
        });
        app.MapGet("/demo/front-desk/reservations/{id}", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.ReservationsRead);
            var b = state.Reservations(DemoSessions.StaffProperty).SingleOrDefault(x => x.Id == id) ?? throw new DemoFault(404, "booking", "Booking not found in staff property.");
            var category = state.Properties().Single(p => p.Id == b.Stay.PropertyId).Rooms.Single(x => x.Id == b.Stay.CategoryId);
            var body = $"<h2>{E(b.Stay.GuestName)}</h2><p>{E(b.Id)} · {E(b.Status)} · {E(b.Payment)}</p><p>{b.Stay.CheckIn} → {b.Stay.CheckOut} · {b.Stay.Adults} adults · {b.Stay.Children} children · {b.Stay.Rooms} rooms</p><p>Assigned: {E(string.Join(", ", b.AssignedRooms))}</p>";
            if (b.Status == "Confirmed")
            {
                body += Form("/demo/front-desk/reservations/" + b.Id, session.Csrf, "<input type='hidden' name='operation' value='assign'>" + string.Join("", category.RoomIds.Select(r => $"<label><input type='checkbox' name='rooms' value='{E(r)}'>{E(r)}</label>")), "Assign room(s)");
                body += Form("/demo/front-desk/reservations/" + b.Id, session.Csrf, "<input type='hidden' name='operation' value='checkin'>", "Check in");
            }
            body += $"<h3>DEMO folio — no real money</h3><table><tr><td>Booked room / tax</td><td>{Money(b.Price.Total)} (tax {Money(b.Price.Tax)})</td></tr>" +
                string.Join("", b.Charges.Select(x => $"<tr><td>{E(x.Description)}</td><td>{Money(x.Amount)}</td></tr>")) +
                string.Join("", b.Payments.Select(x => $"<tr><td>SIMULATED payment: {E(x.Description)}</td><td>-{Money(x.Amount)}</td></tr>")) + $"<tr><th>Balance due</th><th>{Money(b.Balance)}</th></tr></table>";
            if (b.Status == "Checked in")
            {
                foreach (var item in new[] {
                    (Code: "breakfast", Label: "Breakfast · ₹80 DEMO", Permission: HotelPermissions.DiningBreakfastCharge),
                    (Code: "restaurant", Label: "Restaurant · ₹120 DEMO", Permission: HotelPermissions.DiningOrderCreate),
                    (Code: "room-service", Label: "Room service · ₹100 DEMO", Permission: HotelPermissions.DiningOrderCreate) })
                    if (Can(session, item.Permission))
                        body += Form("/demo/front-desk/reservations/" + b.Id, session.Csrf,
                            $"<input type='hidden' name='operation' value='service-charge'><input type='hidden' name='service' value='{item.Code}'><input type='number' name='quantity' min='1' max='10' value='1' required><input type='hidden' name='key' value='{Guid.NewGuid()}'>",
                            "Post " + item.Label + " to DEMO folio");
                foreach (var op in new[] { "payment" })
                    body += Form("/demo/front-desk/reservations/" + b.Id, session.Csrf, $"<input type='hidden' name='operation' value='{op}'><input name='amount' type='number' min='1' required placeholder='Amount in paise'><input name='description' maxlength='150' required placeholder='Fictional description'><input name='key' type='hidden' value='{Guid.NewGuid()}'>", "Add DEMO " + op);
                body += Form("/demo/front-desk/reservations/" + b.Id, session.Csrf, "<input type='hidden' name='operation' value='checkout'>", "Check out — settled folio required");
            }
            body += $"<p><a href='/demo/front-desk/reservations/{E(id)}/invoice'>Preview DEMO invoice</a></p><h3>History</h3><ul>" + string.Join("", b.History.Select(x => "<li>" + E(x) + "</li>")) + "</ul>";
            return Html(Page("Reservation / In-house stay", body));
        });
        app.MapPost("/demo/front-desk/reservations/{id}", async (HttpContext c, string id, DemoSessions sessions, IDemoBookingLifecycle state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            var op = form["operation"].ToString();
            var permission = op switch { "assign" => HotelPermissions.ReservationsManage, "checkin" or "checkout" => HotelPermissions.StaysManage,
                "service-charge" => form["service"].ToString() == "breakfast" ? HotelPermissions.DiningBreakfastCharge : HotelPermissions.DiningOrderCreate,
                "payment" => HotelPermissions.PaymentRecord, _ => "" };
            DemoSessions.AuthorizeStaff(session, permission);
            if (op == "service-charge")
                state.PostServiceCharge(DemoSessions.StaffProperty, id, form["service"].ToString(), int.TryParse(form["quantity"], out var q) ? q : 0, form["key"].ToString());
            else
                state.StaffOperation(DemoSessions.StaffProperty, id, op, form["rooms"].Select(x => x!).ToArray(), form["key"].ToString(), long.TryParse(form["amount"], out var a) ? a : 0, form["description"].ToString());
            return Results.Redirect("/demo/front-desk/reservations/" + Uri.EscapeDataString(id));
        });
        app.MapPost("/demo/front-desk/logout", LogoutStaffAsync).RequireAuthorization();
        app.MapPost("/demo/logout", LogoutStaffAsync).RequireAuthorization(); // Compatibility alias.
        app.MapGet("/demo/front-desk/reservations/{id}/invoice", (HttpContext c, string id, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            Staff(c, s, HotelPermissions.FinanceRead);
            var b = state.Reservations(DemoSessions.StaffProperty).SingleOrDefault(b => b.Id == id) ?? throw new DemoFault(404, "booking", "Demo booking not found.");
            return Html(Page("DEMO INVOICE — NOT A VALID TAX INVOICE", $"<p>Preview only · {E(b.Id)} · {E(b.Stay.GuestName)} · {E(b.Status)}</p><p>Room: {Money(b.Price.Subtotal)} · DEMO tax: {Money(b.Price.Tax)}</p><p>Additional demo charges: {Money(b.Charges.Sum(x => x.Amount))}</p><h3>Total {Money(b.Price.Total + b.Charges.Sum(x => x.Amount))}</h3><p>SIMULATED paid {Money(b.Payments.Sum(x => x.Amount))} · Balance {Money(b.Balance)}</p><p>No GSTIN, tax registration, payment reference or genuine invoice number is issued.</p>"));
        });
        app.MapGet("/demo/platform", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.PlatformManage);
            return Html(Page("Platform administration · DEMO", "<p>Existing platform identity is not impersonated. Controlled demo organizations/properties:</p><ul>" +
                string.Join("", state.Properties().Select(p => "<li>" + E(p.OrganizationId + " · " + p.Name) + "</li>")) + "</ul><p>No implicit property operations are granted to SuperAdmin.</p>", session.Role));
        });
        app.MapGet("/demo/organization", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.OrganizationManage);
            return Html(Page("Organization dashboard · DEMO", "<p>DEMO-ORG-1 only</p><ul>" + string.Join("", state.Properties().Where(p => p.OrganizationId == "DEMO-ORG-1").Select(p => "<li>" + E(p.Name) + "</li>")) + "</ul><a href='/GuestBookings'>Property reservations</a>", session.Role));
        });
        app.MapGet("/demo/hotel", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.ReservationsRead);
            var rows = state.Reservations(DemoSessions.StaffProperty);
            return Html(Page("Hotel dashboard · DEMO", $"<p>{rows.Length} reservations · {rows.Count(b => b.Status == "Checked in")} in-house · {rows.Count(b => b.Status == "Checked out")} completed</p><a href='/GuestBookings'>Reservations Command Desk</a><ul>" + string.Join("", rows.Select(b => "<li>" + E(b.Id + " · " + b.Status) + "</li>")) + "</ul>", session.Role));
        });
        app.MapGet("/demo/accounts", (HttpContext c, DemoSessions s, IDemoBookingLifecycle state) =>
        {
            var session = Staff(c, s, HotelPermissions.FinanceRead);
            return Html(Page("Finance · DEMO", "<p><a href='/Finance'>Open Legacy Finance Console</a></p><table><tr><th>Booking</th><th>Status</th><th>SIMULATED paid / Due</th><th>Preview</th></tr>" + string.Join("", state.Reservations(DemoSessions.StaffProperty).Select(b =>
                $"<tr><td>{E(b.Id)}</td><td>{E(b.Status + " · " + b.Payment)}</td><td>{Money(b.Payments.Sum(x => x.Amount))} / {Money(b.Balance)}</td><td><a href='/demo/front-desk/reservations/{E(b.Id)}/invoice'>DEMO invoice / folio preview</a></td></tr>")) + "</table>", session.Role));
        });
        app.MapGet("/demo/kitchen", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
        {
            var session = Staff(c, s, HotelPermissions.DiningKdsUpdate);
            var rows = state.StaffDiningOrders(DemoSessions.StaffProperty);
            var body = "<h2>Kitchen order tickets · DEMO</h2><table><tr><th>Order</th><th>Booking</th><th>Item</th><th>Status</th><th>Action</th></tr>" +
                string.Join("", rows.Select(o => $"<tr><td>{E(o.Id)}</td><td>{E(o.BookingId)}</td><td>{E(o.ItemName)} × {o.Quantity}</td><td>{E(o.Status)}</td><td>" +
                    (o.Status == "Delivered" ? "Delivered" : Can(session, o.Status is "Ready" or "OutForDelivery" ? HotelPermissions.DiningOrderDeliver : HotelPermissions.DiningKdsUpdate) ?
                        Form("/demo/kitchen/orders/" + o.Id, session.Csrf, $"<input type='hidden' name='status' value='{(o.Status is "New" or "Accepted" ? "Preparing" : o.Status == "Preparing" ? "Ready" : "Delivered")}'>",
                            o.Status is "New" or "Accepted" ? "Start preparing" : o.Status == "Preparing" ? "Mark ready" : "Deliver and post Demo folio") : "Requires dining delivery permission") + "</td></tr>")) + "</table>";
            return Html(Page("Kitchen / KOT · DEMO", body, session.Role));
        });
        app.MapPost("/demo/kitchen/orders/{id}", async (HttpContext c, string id, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            var status = form["status"].ToString();
            DemoSessions.AuthorizeStaff(session, status is "Delivered" or "OutForDelivery" ? HotelPermissions.DiningOrderDeliver : HotelPermissions.DiningKdsUpdate);
            state.AdvanceDiningOrder(DemoSessions.StaffProperty, id, status);
            return Results.Redirect("/demo/kitchen");
        });
        app.MapGet("/demo/dining", (HttpContext c, DemoSessions s, DemoWorkspace state, IDemoBookingLifecycle bookings) =>
        {
            var session = Staff(c, s, HotelPermissions.DiningOrderCreate);
            var occupied = bookings.Reservations(DemoSessions.StaffProperty).Where(b => b.Status == "Checked in").ToArray();
            var body = "<h2>Restaurant / room service · DEMO</h2><p>New orders enter the shared Kitchen ticket queue. Delivery posts the backend menu price to the stay folio.</p>" +
                Form("/demo/dining/orders", session.Csrf,
                    "<label>In-house stay<select name='bookingId'>" + string.Join("", occupied.Select(b => $"<option value='{E(b.Id)}'>{E(b.Stay.GuestName)} · {E(b.Id)}</option>")) + "</select></label>" +
                    "<label>Item<select name='itemCode'>" + string.Join("", state.DiningMenu().Select(i => $"<option value='{E(i.Code)}'>{E(i.Name)} · {Money(i.PriceMinor)}</option>")) + "</select></label><input name='quantity' type='number' min='1' max='10' value='1' required>", "Place Demo dining order") +
                "<p><a href='/demo/kitchen'>Open Kitchen tickets</a></p>";
            return Html(Page("Dining · DEMO", body, session.Role));
        });
        app.MapPost("/demo/dining/orders", async (HttpContext c, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            DemoSessions.AuthorizeStaff(session, HotelPermissions.DiningOrderCreate);
            state.PlaceStaffDiningOrder(DemoSessions.StaffProperty, form["bookingId"].ToString(), form["itemCode"].ToString(),
                int.TryParse(form["quantity"], out var quantity) ? quantity : 0);
            return Results.Redirect("/demo/kitchen");
        });
        app.MapGet("/demo/housekeeping", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
        {
            var session = Staff(c, s, HotelPermissions.HousekeepingWork);
            var rows = state.RoomStates(DemoSessions.StaffProperty);
            var body = "<h2>Room turnover · DEMO</h2><p>Checkout marks rooms Dirty. Housekeeping starts cleaning; an existing inspection grant is required to make a room Ready for check-in.</p>" +
                "<table><tr><th>Room</th><th>Status</th><th>Note</th><th>Action</th></tr>" +
                string.Join("", rows.Select(r => $"<tr><td>{E(r.RoomId)}</td><td>{E(r.Status)}</td><td>{E(r.Note)}</td><td>" +
                    (r.Status == "Dirty" ? Form("/demo/housekeeping/rooms/" + r.RoomId, session.Csrf,
                        "<input type='hidden' name='status' value='Cleaning'>", "Start cleaning") :
                     r.Status == "Cleaning" ? Form("/demo/housekeeping/rooms/" + r.RoomId, session.Csrf,
                        "<input type='hidden' name='status' value='Inspected'>", "Mark cleaned") :
                     r.Status == "Inspected" && Can(session, HotelPermissions.HousekeepingInspect) ?
                        Form("/demo/housekeeping/rooms/" + r.RoomId, session.Csrf,
                            "<input type='hidden' name='status' value='Ready'>", "Pass inspection and mark Ready") : "—") + "</td></tr>")) + "</table>";
            return Html(Page("Housekeeping · DEMO", body, session.Role));
        });
        app.MapPost("/demo/housekeeping/rooms/{id}", async (HttpContext c, string id, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            var next = form["status"].ToString();
            DemoSessions.AuthorizeStaff(session, next is "Ready" or "Dirty" ? HotelPermissions.HousekeepingInspect : HotelPermissions.HousekeepingWork);
            state.TransitionRoomState(DemoSessions.StaffProperty, id, next, null);
            return Results.Redirect("/demo/housekeeping");
        });
        app.MapGet("/demo/maintenance", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
        {
            var session = Staff(c, s, HotelPermissions.MaintenanceWork);
            var rooms = state.RoomStates(DemoSessions.StaffProperty);
            var orders = state.WorkOrders(DemoSessions.StaffProperty);
            var body = "<h2>Work orders · DEMO</h2><p>Manager approval blocks a vacant room from Demo availability. Release leaves it Dirty for Housekeeping turnover.</p>" +
                Form("/demo/maintenance/orders", session.Csrf,
                    "<label>Room<select name='roomId'>" + string.Join("", rooms.Select(r => $"<option value='{E(r.RoomId)}'>{E(r.RoomId)} · {E(r.Status)}</option>")) +
                    "</select></label><input name='description' maxlength='200' required placeholder='Fictional issue'>", "Open Demo work order") +
                "<table><tr><th>Room</th><th>Issue</th><th>Status</th><th>Next step</th></tr>" +
                string.Join("", orders.Select(o => $"<tr><td>{E(o.RoomId)}</td><td>{E(o.Description)}</td><td>{E(o.Status)}</td><td>" +
                    (o.Status == "Released" ? "Released" : Can(session, o.Status is "Open" or "Resolved" ? HotelPermissions.MaintenanceApprove : HotelPermissions.MaintenanceWork) ?
                        Form("/demo/maintenance/orders/" + o.Id, session.Csrf,
                            $"<input type='hidden' name='status' value='{(o.Status == "Open" ? "Approved" : o.Status == "Approved" ? "Resolved" : "Released")}'>",
                            o.Status == "Open" ? "Approve room block" : o.Status == "Approved" ? "Mark resolved" : "Release to Housekeeping") : "Manager approval required") + "</td></tr>")) + "</table>";
            return Html(Page("Maintenance · DEMO", body, session.Role));
        });
        app.MapPost("/demo/maintenance/orders", async (HttpContext c, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            DemoSessions.AuthorizeStaff(session, HotelPermissions.MaintenanceWork);
            state.OpenWorkOrder(DemoSessions.StaffProperty, form["roomId"].ToString(), form["description"].ToString());
            return Results.Redirect("/demo/maintenance");
        });
        app.MapPost("/demo/maintenance/orders/{id}", async (HttpContext c, string id, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            var next = form["status"].ToString();
            DemoSessions.AuthorizeStaff(session, next is "Approved" or "Released" ? HotelPermissions.MaintenanceApprove : HotelPermissions.MaintenanceWork);
            state.TransitionWorkOrder(DemoSessions.StaffProperty, id, next);
            return Results.Redirect("/demo/maintenance");
        });
        app.MapGet("/demo/stores", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
        {
            var session = Staff(c, s, HotelPermissions.PurchasesManage);
            var body = "<h2>Demo stores stock</h2><p>Illustrative menu inventory only. Kitchen orders reduce these counts; receipts restore stock. No real supplier, invoice or payment is created.</p>" +
                "<table><tr><th>Item</th><th>On hand</th></tr>" +
                string.Join("", state.Stocks(DemoSessions.StaffProperty).Select(x => $"<tr><td>{E(x.ItemName)}</td><td>{x.OnHand}</td></tr>")) + "</table>" +
                Form("/demo/stores/receipts", session.Csrf,
                    "<label>Item<select name='itemCode'>" + string.Join("", state.Stocks(DemoSessions.StaffProperty).Select(x => $"<option value='{E(x.ItemCode)}'>{E(x.ItemName)}</option>")) +
                    "</select></label><input name='quantity' type='number' min='1' max='100' value='1' required><input name='supplier' maxlength='100' required placeholder='Fictional supplier'><input name='key' type='hidden' value='" + Guid.NewGuid() + "'>",
                    "Record simulated stock receipt") +
                "<h3>Receipts</h3><ul>" + string.Join("", state.StoreReceipts(DemoSessions.StaffProperty).Select(r => $"<li>{E(r.Supplier)} · {E(r.ItemCode)} × {r.Quantity} · DEMO</li>")) + "</ul>";
            return Html(Page("Inventory & Stores · DEMO", body, session.Role));
        });
        app.MapPost("/demo/stores/receipts", async (HttpContext c, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            DemoSessions.AuthorizeStaff(session, HotelPermissions.PurchasesManage);
            state.Restock(DemoSessions.StaffProperty, form["itemCode"].ToString(),
                int.TryParse(form["quantity"], out var quantity) ? quantity : 0,
                form["supplier"].ToString(), form["key"].ToString());
            return Results.Redirect("/demo/stores");
        });
        app.MapGet("/demo/guest-services", (HttpContext c, DemoSessions s, DemoWorkspace state) =>
        {
            var session = Staff(c, s, HotelPermissions.GuestServicesWork);
            var rows = state.StaffGuestRequests(DemoSessions.StaffProperty);
            var body = "<h2>Guest requests · DEMO</h2><p>Customer requests from in-house stays share this backend workspace. No charge or outside service is created.</p>" +
                "<table><tr><th>Stay</th><th>Request</th><th>Status</th><th>Action</th></tr>" +
                string.Join("", rows.Select(r => $"<tr><td>{E(r.BookingId)}</td><td>{E(r.Description)}</td><td>{E(r.Status)}</td><td>" +
                    (r.Status == "Completed" ? "Completed" : Form("/demo/guest-services/requests/" + r.Id, session.Csrf,
                        $"<input type='hidden' name='status' value='{(r.Status == "Open" ? "In progress" : "Completed")}'>",
                        r.Status == "Open" ? "Start" : "Complete")) + "</td></tr>")) + "</table>";
            return Html(Page("Guest Services · DEMO", body, session.Role));
        });
        app.MapPost("/demo/guest-services/requests/{id}", async (HttpContext c, string id, DemoSessions sessions, DemoWorkspace state) =>
        {
            var session = sessions.Require(c.Request.Cookies[Cookie], true);
            var form = await c.Request.ReadFormAsync(); CheckCsrf(session, form["csrf"].ToString());
            DemoSessions.AuthorizeStaff(session, HotelPermissions.GuestServicesWork);
            state.AdvanceGuestRequest(DemoSessions.StaffProperty, id, form["status"].ToString());
            return Results.Redirect("/demo/guest-services");
        });
        // Only known, existing presentation assets. No generic webroot or upload exposure.
        foreach (var name in new[] { "sharannos-tokens.css", "sharannos-shell.css", "sharannos-operations.css", "sharannos-frontoffice.css" })
        {
            var asset = name;
            app.MapGet("/demo/styles/" + asset, () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "css", asset), "text/css"));
        }
    }
    public static async Task<IResult> LogoutStaffAsync(HttpContext context, DemoSessions sessions, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery)
    {
        var session = sessions.Require(context.Request.Cookies[Cookie], true);
        var form = await context.Request.ReadFormAsync();
        if (form.ContainsKey("__RequestVerificationToken") || context.Request.Headers.ContainsKey("RequestVerificationToken"))
        {
            try { await antiforgery.ValidateRequestAsync(context); }
            catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
            { return Results.Problem(statusCode: 400, title: "Invalid demo logout antiforgery token."); }
        }
        else
        {
            // The standalone /demo page uses a random, session-bound form token.
            // Razor forms always take the ASP.NET antiforgery path above; an invalid
            // framework token can never fall back to this alternative.
            if (string.IsNullOrWhiteSpace(form["csrf"]))
                return Results.Problem(statusCode: 400, title: "Demo logout antiforgery token required.");
            CheckCsrf(session, form["csrf"].ToString());
        }
        sessions.Revoke(session.Token);
        context.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/demo" });
        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
        return Results.Redirect("/demo/front-desk/login");
    }
    private static void CheckCsrf(DemoSession s, string value)
    { if (value != s.Csrf) throw new DemoFault(403, "csrf", "Invalid demo form token."); }
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Money(long n) => "INR " + (n / 100m).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
    private static IResult Html(string s) => Results.Content(s, "text/html; charset=utf-8");
    private static string Form(string action, string csrf, string fields, string text) => $"<form method='post' action='{E(action)}'><input type='hidden' name='csrf' value='{E(csrf)}'>{fields}<button>{E(text)}</button></form>";
    private static string Page(string title, string body, string? role = null)
    {
        var nav = role switch
        {
            HotelRoles.SharannOSSuperAdmin => "<a href='/demo/platform'>Platform Admin</a>",
            HotelRoles.OrganizationAdmin => "<a href='/demo/organization'>Organization</a> · <a href='/Dashboard'>Command Center</a> · <a href='/GuestBookings'>Reservations</a>",
            HotelRoles.HotelManager => "<a href='/Dashboard'>Command Center</a> · <a href='/GuestBookings'>Reservations</a> · <a href='/demo/housekeeping'>Housekeeping</a> · <a href='/demo/maintenance'>Maintenance</a> · <a href='/demo/dining'>Dining</a> · <a href='/demo/stores'>Stores</a> · <a href='/demo/guest-services'>Guest Services</a> · <a href='/Finance'>Finance</a>",
            HotelRoles.Accounts => "<a href='/Finance'>Finance Console</a> · <a href='/demo/accounts'>Demo Folios</a> · <a href='/demo/stores'>Stores</a>",
            HotelRoles.FrontDesk => "<a href='/GuestBookings'>Reservations</a> · <a href='/RoomService/CheckIn'>Arrivals &amp; Check-In</a> · <a href='/RoomService/Departures'>Departures</a> · <a href='/demo/front-desk'>Demo Desk</a>",
            HotelRoles.KitchenChef => "<a href='/demo/kitchen'>Kitchen tickets</a>",
            HotelRoles.FnbService => "<a href='/demo/dining'>Dining</a> · <a href='/demo/kitchen'>Kitchen tickets</a>",
            HotelRoles.Housekeeping => "<a href='/demo/housekeeping'>Room turnover</a>",
            HotelRoles.Maintenance => "<a href='/demo/maintenance'>Work orders</a>",
            HotelRoles.Concierge => "<a href='/demo/guest-services'>Guest requests</a>",
            _ => "Demo Staff Sign-In"
        };
        return "<!doctype html><html><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>SharannOS DEMO</title>" +
            "<link rel='stylesheet' href='/demo/styles/sharannos-tokens.css'><link rel='stylesheet' href='/demo/styles/sharannos-shell.css'><link rel='stylesheet' href='/demo/styles/sharannos-frontoffice.css'>" +
            "<style>body{margin:0;background:#faf7f2;color:#302329;font:16px system-ui}.sh-masthead{background:#66152b;color:white;padding:20px;position:static}aside{padding:20px;background:#f1e7da}main{max-width:1100px;margin:auto;padding:24px}table{width:100%;border-collapse:collapse;background:white}td,th{padding:14px;text-align:left;border-bottom:1px solid #e8d8c4}th{background:#f1e7da}form{padding:16px;margin:12px 0;background:white;border:1px solid #e8d8c4;border-radius:12px}input{margin:8px;padding:10px;max-width:90%}button{background:#66152b;color:white;border:0;border-radius:6px;padding:12px}a{color:#66152b}h2,h3{color:#66152b}.demo{padding:12px;background:#f8dea9;font-weight:bold}@media(max-width:600px){main{padding:10px}table{display:block;overflow:auto}}</style></head><body><header class='sh-masthead'>SHARANNOS · Hotel Management</header><div class='demo'>DEVELOPMENT DEMO — NO REAL RESERVATIONS, MONEY OR TAX INVOICES</div><aside>" + nav + "</aside><main><h1>" + E(title) + "</h1>" + body + "</main></body></html>";
    }
}
