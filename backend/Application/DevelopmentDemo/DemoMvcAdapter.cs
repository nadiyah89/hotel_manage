using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed class DemoHotelAuthorizationSource(DemoSessions sessions) : IHotelAuthorizationSource
{
    public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var role = principal.FindFirstValue(ClaimTypes.Role);
        var actor = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(role) ||
            !sessions.StaffAccessCodes.ContainsKey(role))
            return Task.FromResult(HotelAuthorizationSnapshot.Denied);
        try
        {
            var session = sessions.Require(principal.FindFirstValue(DemoSessions.SessionClaim), true);
            if (session.Role != role || actor != "DEMO-STAFF-" + role) return Task.FromResult(HotelAuthorizationSnapshot.Denied);
        }
        catch (DemoFault) { return Task.FromResult(HotelAuthorizationSnapshot.Denied); }

        var scope = role == HotelRoles.SharannOSSuperAdmin
            ? HotelAuthorizationScope.Platform()
            : role == HotelRoles.OrganizationAdmin
                ? HotelAuthorizationScope.Organization(1)
                : HotelAuthorizationScope.Property(1, 1);

        var snapshot = new HotelAuthorizationSnapshot(
            actor,
            true,
            [new(1, true, Name: "DEMO Org 1")],
            [new(1, 1, true, Name: "DEMO Jaipur")],
            [new(scope, [role], CanConfigureProperty: role is HotelRoles.OrganizationAdmin or HotelRoles.HotelManager)],
            SelectedPropertyId: 1);
        return Task.FromResult(snapshot);
    }
}

public sealed class DemoTenantContext(IHttpContextAccessor? accessor = null, DemoSessions? sessions = null) : ITenantContext
{
    private static readonly TenantPropertyContext Context = new(1, 1, "DEMO Org 1", "DEMO Jaipur", false, [1]);
    private bool HasPropertyContext()
    {
        // Parameterless construction is reserved for controlled offline test doubles.
        if (accessor == null) return true;
        var user = accessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true || sessions == null) return false;
        try
        {
            var session = sessions.Require(user.FindFirstValue(DemoSessions.SessionClaim), true);
            return session.Role == user.FindFirstValue(ClaimTypes.Role) && session.Role != HotelRoles.SharannOSSuperAdmin;
        }
        catch (DemoFault) { return false; }
    }
    public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        HasPropertyContext() ? Task.FromResult(Context) : throw new HotelScopeUnavailableException();
    public Task<bool> CanAccessPropertyAsync(int propertyId, CancellationToken cancellationToken = default) => Task.FromResult(HasPropertyContext() && propertyId == 1);
    public Task<bool> CanAccessTenantAsync(int tenantId, CancellationToken cancellationToken = default) => Task.FromResult(HasPropertyContext() && tenantId == 1);
    public Task SelectPropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        HasPropertyContext() && propertyId == 1 ? Task.CompletedTask : throw new UnauthorizedAccessException("Demo staff are scoped to DEMO property 1.");
}

public sealed class DemoEndpointScopeResolver(IDemoBookingLifecycle demo) : IHotelEndpointScopeResolver
{
    public Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id, ActionExecutingContext context)
    {
        if (target == HotelEndpointTarget.Platform)
            return Task.FromResult<HotelAuthorizationScope?>(HotelAuthorizationScope.Platform());
        if (target == HotelEndpointTarget.CallerOrganization)
            return Task.FromResult<HotelAuthorizationScope?>(HotelAuthorizationScope.Organization(1));
        if (target == HotelEndpointTarget.CurrentProperty || (target == HotelEndpointTarget.RequestedProperty && id is null))
            return Task.FromResult<HotelAuthorizationScope?>(HotelAuthorizationScope.Property(1, 1));
        if (id is int key && key > 0)
        {
            var valid = target switch
            {
                HotelEndpointTarget.Property or HotelEndpointTarget.RequestedProperty => key == 1,
                HotelEndpointTarget.Room => demo.ResolveRoomId(key) is string rid && demo.Properties().Single(p => p.Id == DemoSessions.StaffProperty).Rooms.Any(c => c.RoomIds.Contains(rid)),
                HotelEndpointTarget.RoomCategory => DemoMvcMapper.Categories(demo).Any(c => c.Id == key),
                HotelEndpointTarget.Booking or HotelEndpointTarget.Stay or HotelEndpointTarget.Folio =>
                    demo.ResolveBookingId(key) is string bid &&
                    demo.Reservations(DemoSessions.StaffProperty).Any(b => b.Id == bid),
                _ => false
            };
            return Task.FromResult(valid ? HotelAuthorizationScope.Property(1, 1) : null);
        }
        return Task.FromResult<HotelAuthorizationScope?>(null);
    }
}

public static class DemoMvcMapper
{
    public static List<RoomCategory> Categories(IDemoBookingLifecycle demo)
    {
        var property = demo.Properties().Single(p => p.Id == DemoSessions.StaffProperty);
        return property.Rooms.Select((c, i) => new RoomCategory
        {
            Id = i + 1,
            PropertyId = 1,
            CategoryName = c.Name,
            ShortCode = c.Id,
            BasePrice = c.NightlyPaise / 100m,
            MaxAdults = c.Adults,
            MaxChildren = c.Children,
            IsActive = true
        }).ToList();
    }

    public static List<Room> Rooms(IDemoBookingLifecycle demo)
    {
        var property = demo.Properties().Single(p => p.Id == DemoSessions.StaffProperty);
        var categories = Categories(demo);
        var list = new List<Room>();
        for (var ci = 0; ci < property.Rooms.Length; ci++)
        {
            var cat = property.Rooms[ci];
            foreach (var roomId in cat.RoomIds)
            {
                list.Add(new Room
                {
                    ID = demo.NumericKey(roomId),
                    PropertyId = 1,
                    RoomCategoryId = categories[ci].Id,
                    Name = roomId,
                    Floor = 1,
                    Status = 1,
                    Price = (int)(cat.NightlyPaise / 100),
                    RoomCategory = categories[ci]
                });
            }
        }
        return list;
    }

    public static Dictionary<int, Dotnetdashboard.Domain.Operations.RoomOperation> RoomOperations(IDemoBookingLifecycle demo)
    {
        var occupied = demo.Reservations(DemoSessions.StaffProperty).Where(b => b.Status == "Checked in").SelectMany(b => b.AssignedRooms).ToHashSet();
        var cleaning = demo.RoomStates(DemoSessions.StaffProperty).ToDictionary(r => r.RoomId, r => r.Status);
        return Rooms(demo).ToDictionary(r => r.ID, r => new Dotnetdashboard.Domain.Operations.RoomOperation
        { RoomId = r.ID, CleaningStatus = occupied.Contains(r.Name) ? "Occupied" :
            cleaning.GetValueOrDefault(r.Name) == "Ready" ? "Clean" : cleaning.GetValueOrDefault(r.Name) ?? "Clean",
            UpdatedBy = "DEMO in-memory Housekeeping" });
    }
    public static GuestBooking ToGuestBooking(IDemoBookingLifecycle demo, DemoBookingRecord b)
    {
        var key = demo.NumericKey(b.Id);
        var assignedId = b.AssignedRooms.Length > 0 ? demo.NumericKey(b.AssignedRooms[0]) : (int?)null;
        return new GuestBooking
        {
            Id = key,
            PropertyId = 1,
            RoomCategoryId = 1,
            RoomName = b.Stay.CategoryId,
            GuestName = b.Stay.GuestName,
            MobileNo = b.Stay.Phone,
            Email = b.Stay.Email,
            CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
            CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
            Adults = b.Stay.Adults,
            Children = b.Stay.Children,
            SpecialRequest = $"{b.Id} · DEMO · {b.Stay.Requests}".Trim(' ', '·'),
            Status = b.Status,
            BoardPlan = b.BoardPlan,
            Source = b.Source,
            AssignedRoomId = assignedId,
            AssignedRoomName = string.Join(", ", b.AssignedRooms),
            SubTotal = b.Price.Subtotal / 100m,
            TaxAmount = b.Price.Tax / 100m,
            GrandTotal = b.Price.Total / 100m,
            PaymentGuaranteeType = b.PaymentMethod,
            PaymentStatus = b.Payment
        };
    }

    public static object ToReservationQuickView(IDemoBookingLifecycle demo, DemoBookingRecord record)
    {
        var b = ToGuestBooking(demo, record);
        var eligibility = demo.CheckInEligibility(record.Stay.PropertyId, record.Id);
        var category = demo.Properties().Single(p => p.Id == record.Stay.PropertyId).Rooms.Single(c => c.Id == record.Stay.CategoryId);
        return new
        {
            id = b.Id, reference = record.Id, guestName = b.GuestName, mobileNo = b.MobileNo, email = b.Email,
            status = b.Status, source = b.Source, sourceLabel = ReservationSource.Label(b.Source),
            checkInDate = b.CheckInDate.ToString("yyyy-MM-dd"), checkOutDate = b.CheckOutDate.ToString("yyyy-MM-dd"),
            nights = record.Stay.CheckOut.DayNumber - record.Stay.CheckIn.DayNumber, adults = b.Adults, children = b.Children,
            boardPlan = b.BoardPlan, specialRequest = b.SpecialRequest, guestPreferences = b.GuestPreferences,
            arrivalEstimatedTime = b.ArrivalEstimatedTime, subTotal = b.SubTotal, taxAmount = b.TaxAmount,
            grandTotal = b.GrandTotal, enhancementsTotal = b.EnhancementsTotal, enhancements = Array.Empty<object>(),
            paymentGuaranteeType = b.PaymentGuaranteeType, paymentStatus = b.PaymentStatus, roomCategoryId = b.RoomCategoryId,
            assignedRoomId = b.AssignedRoomId, assignedRoomName = b.AssignedRoomName, roomName = category.Name,
            roomCategory = category.Name, roomCleanliness = eligibility.RoomCleanliness, isRoomReady = eligibility.IsRoomReady,
            canCheckIn = eligibility.CanCheckIn, vipTier = "Standard", hasTransport = false, transportStatus = (string?)null,
            balance = record.Balance / 100m
        };
    }

    public static CheckIn ToCheckIn(IDemoBookingLifecycle demo, DemoBookingRecord b) => new()
    {
        Id = demo.NumericKey(b.Id),
        PropertyId = 1,
        GuestName = b.Stay.GuestName,
        MobileNo = b.Stay.Phone,
        Email = b.Stay.Email,
        RoomId = b.AssignedRooms.Length > 0 ? demo.NumericKey(b.AssignedRooms[0]) : 0,
        CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
        CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
        Adults = b.Stay.Adults,
        Children = b.Stay.Children,
        Remarks = $"{b.Id} · DEMO",
        TotalAmount = (b.Price.Total + b.Charges.Sum(x => x.Amount)) / 100m,
        AdvancePaid = b.Payments.Sum(x => x.Amount) / 100m,
        BoardPlan = b.BoardPlan
    };

    public static DepartureDeskItemViewModel ToDeparture(IDemoBookingLifecycle demo, DemoBookingRecord b)
    {
        var key = demo.NumericKey(b.Id);
        var settled = b.Balance == 0;
        return new DepartureDeskItemViewModel
        {
            StayId = key,
            GuestName = b.Stay.GuestName,
            MobileNo = b.Stay.Phone,
            Email = b.Stay.Email ?? string.Empty,
            Adults = b.Stay.Adults,
            Children = b.Stay.Children,
            BoardPlan = b.BoardPlan,
            Remarks = b.Stay.Requests ?? string.Empty,
            RoomId = b.AssignedRooms.Length > 0 ? demo.NumericKey(b.AssignedRooms[0]) : 0,
            RoomName = string.Join(", ", b.AssignedRooms),
            RoomType = b.Stay.CategoryId,
            CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
            CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
            Nights = Math.Max(1, b.Stay.CheckOut.DayNumber - b.Stay.CheckIn.DayNumber),
            TotalAmount = (b.Price.Total + b.Charges.Sum(x => x.Amount)) / 100m,
            AdvancePaid = b.Payments.Sum(x => x.Amount) / 100m,
            OutstandingBalance = b.Balance / 100m,
            IsSettled = settled,
            IsReadyForCheckout = settled,
            CleaningStatus = "Demo"
        };
    }

    public static FinanceWorkspaceViewModel ToFinanceWorkspace(IDemoBookingLifecycle demo, ClaimsPrincipal user, string tab, string? search)
    {
        var rows = demo.Reservations(DemoSessions.StaffProperty);
        var role = user.FindFirstValue(ClaimTypes.Role) ?? "Staff";
        var ledger = rows.Where(b => b.Status is "Checked in" or "Checked out").Where(b => string.IsNullOrWhiteSpace(search) ||
            b.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            b.Stay.GuestName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(b =>
            {
                var key = demo.NumericKey(b.Id);
                return new GuestLedgerItemViewModel
                {
                    FolioId = key,
                    CheckInId = key,
                    RoomId = b.AssignedRooms.Length > 0 ? demo.NumericKey(b.AssignedRooms[0]) : 0,
                    RoomName = b.AssignedRooms.Length > 0 ? string.Join(", ", b.AssignedRooms) : "Unassigned",
                    GuestName = $"{b.Stay.GuestName} ({b.Id})",
                    MobileNo = b.Stay.Phone,
                    CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
                    CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
                    Status = b.Balance == 0 ? "Settled" : b.Status,
                    SubTotal = b.Price.Subtotal / 100m,
                    TaxTotal = b.Price.Tax / 100m,
                    GrandTotal = (b.Price.Total + b.Charges.Sum(x => x.Amount)) / 100m,
                    PaymentsSum = b.Payments.Sum(x => x.Amount) / 100m,
                    OutstandingBalance = b.Balance / 100m
                };
            }).ToList();

        return new FinanceWorkspaceViewModel
        {
            PropertyId = 1,
            PropertyName = "DEMO Jaipur (DEVELOPMENT DEMO — NOT REAL)",
            BusinessDate = demo.Today().ToDateTime(TimeOnly.MinValue),
            IsBusinessDateOpen = true,
            CurrentUserName = user.Identity?.Name ?? "Demo Staff",
            CurrentUserRole = role,
            ActiveTab = tab,
            SearchQuery = search ?? "",
            CanManageAdminFinance = role is HotelRoles.HotelManager or HotelRoles.OrganizationAdmin,
            CanRecordPayments = HotelRolePermissions.Has([role], HotelPermissions.PaymentRecord),
            CanVoidOrDiscount = false,
            TodayRoomRevenue = rows.Sum(b => b.Price.Total) / 100m,
            TodayRevenuePosted = rows.Sum(b => b.Price.Total + b.Charges.Sum(c => c.Amount)) / 100m,
            TodayPaymentsCollected = rows.Sum(b => b.Payments.Sum(p => p.Amount)) / 100m,
            InHouseReceivables = rows.Where(b => b.Status == "Checked in").Sum(b => b.Balance) / 100m,
            OpenFoliosCount = ledger.Count(l => l.Status != "Settled"),
            TotalInHouseStaysCount = rows.Count(b => b.Status == "Checked in"),
            GuestLedger = ledger
        };
    }

    public static FolioDrawerViewModel ToFolioDrawer(IDemoBookingLifecycle demo, DemoBookingRecord b, bool canPay)
    {
        var invoice = ToInvoice(demo, b);
        var key = demo.NumericKey(b.Id);
        return new FolioDrawerViewModel
        {
            FolioId = key, CheckInId = key, GuestName = b.Stay.GuestName + " (DEMO)", RoomName = string.Join(", ", b.AssignedRooms),
            MobileNo = b.Stay.Phone, Email = b.Stay.Email, CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue), CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
            OpenedAt = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue), Status = b.Status == "Checked out" ? "Closed" : "Open",
            SubTotal = invoice.SubTotal, TaxTotal = invoice.TaxAmount, GrandTotal = invoice.GrandTotal, TotalPaid = invoice.PaidAmount,
            OutstandingBalance = invoice.BalanceDue, IsSettled = invoice.BalanceDue == 0, CanRecordPayment = canPay && b.Status == "Checked in",
            CanVoidOrDiscount = false, HasInvoice = true, InvoiceId = key, InvoiceNumber = invoice.InvoiceNumber,
            Items = invoice.Items.Select((i, index) => new FolioDrawerItemViewModel { Id = index + 1, Type = "DEMO",
                Description = i.Description, Quantity = i.Quantity, UnitPrice = i.UnitPrice, NetAmount = i.NetAmount,
                TaxAmount = i.TaxAmount, PostedBy = "Development demo", PostedAt = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue) }).ToList(),
            Payments = b.Payments.Select((p, index) => new FolioDrawerPaymentViewModel { Id = index + 1, Amount = p.Amount / 100m,
                Method = "SIMULATED", Reference = p.Description, Status = "Demo only — no money received", RecordedBy = "Development demo", Timestamp = p.CreatedAtUtc?.UtcDateTime ?? DateTime.MinValue }).ToList()
        };
    }
    public static InvoiceViewModel ToInvoice(IDemoBookingLifecycle demo, DemoBookingRecord b)
    {
        var key = demo.NumericKey(b.Id);
        var items = new List<InvoiceItemViewModel>
        {
            new()
            {
                Id = 1,
                Type = "Room",
                Description = $"DEMO Stay ({b.Stay.CategoryId}, {b.Stay.Rooms} room(s)) — NOT A TAX INVOICE",
                Quantity = Math.Max(1, b.Stay.CheckOut.DayNumber - b.Stay.CheckIn.DayNumber) * b.Stay.Rooms,
                UnitPrice = b.Price.Subtotal / 100m / (Math.Max(1, b.Stay.CheckOut.DayNumber - b.Stay.CheckIn.DayNumber) * b.Stay.Rooms),
                TaxAmount = b.Price.Tax / 100m,
                NetAmount = b.Price.Total / 100m
            }
        };
        items.AddRange(b.Charges.Select((c, i) => new InvoiceItemViewModel
        {
            Id = i + 2,
            Type = "DemoCharge",
            Description = c.Description,
            Quantity = 1,
            UnitPrice = c.Amount / 100m,
            NetAmount = c.Amount / 100m
        }));
        var payments = b.Payments.Select((p, i) => new InvoicePaymentViewModel
        {
            Id = i + 1,
            Method = "SIMULATED",
            Amount = p.Amount / 100m,
            Reference = p.Description,
            Date = p.CreatedAtUtc?.UtcDateTime ?? DateTime.MinValue
        }).ToList();

        return new InvoiceViewModel
        {
            InvoiceId = key,
            InvoiceNumber = $"DEMO-INV-{b.Id}",
            FolioId = key,
            CheckInId = key,
            HotelName = "DEMO Jaipur (DEVELOPMENT DEMO — NOT A VALID TAX INVOICE)",
            HotelAddress = "Illustrative Demo Property — No GSTIN Issued",
            GuestName = b.Stay.GuestName,
            RoomName = b.AssignedRooms.Length > 0 ? string.Join(", ", b.AssignedRooms) : b.Stay.CategoryId,
            StayArrivalDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
            StayDepartureDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
            SubTotal = (b.Price.Subtotal + b.Charges.Sum(x => x.Amount)) / 100m,
            TaxAmount = b.Price.Tax / 100m,
            GrandTotal = (b.Price.Total + b.Charges.Sum(x => x.Amount)) / 100m,
            PaidAmount = b.Payments.Sum(x => x.Amount) / 100m,
            BalanceDue = b.Balance / 100m,
            Status = b.Balance == 0 ? "Demo Settled" : "Demo Open",
            IssuedAt = DateTime.UtcNow,
            IssuedBy = "Development Demo",
            Items = items,
            Payments = payments
        };
    }

    public static CommandCenterViewModel ToCommandCenter(IDemoBookingLifecycle demo, ClaimsPrincipal user)
    {
        var rows = demo.Reservations(DemoSessions.StaffProperty);
        var rooms = Rooms(demo);
        var role = user.FindFirstValue(ClaimTypes.Role) ?? "Staff";
        var inHouse = rows.Where(b => b.Status == "Checked in").ToList();
        var occupiedIds = inHouse.SelectMany(b => b.AssignedRooms).ToHashSet(StringComparer.Ordinal);
        return new CommandCenterViewModel
        {
            PropertyId = 1,
            PropertyName = "DEMO Jaipur (DEVELOPMENT DEMO — NOT REAL)",
            BusinessDate = demo.Today().ToDateTime(TimeOnly.MinValue),
            IsBusinessDateOpen = true,
            UserRole = role,
            CanViewFinancials = role is HotelRoles.HotelManager or HotelRoles.OrganizationAdmin or HotelRoles.Accounts,
            CanManageRooms = role is HotelRoles.HotelManager or HotelRoles.OrganizationAdmin,
            CanPerformCheckIn = role is HotelRoles.FrontDesk or HotelRoles.HotelManager or HotelRoles.OrganizationAdmin,
            Telemetry = new CommandCenterTelemetryModel
            {
                TotalRooms = rooms.Count,
                OccupiedRooms = occupiedIds.Count,
                AvailableRooms = Math.Max(0, rooms.Count - occupiedIds.Count),
                OccupancyPercent = rooms.Count == 0 ? 0 : Math.Round(occupiedIds.Count * 100m / rooms.Count, 1),
                ArrivalsExpected = rows.Count(b => b.Status == "Confirmed"),
                DeparturesExpected = inHouse.Count,
                InHouseGuests = inHouse.Sum(b => b.Stay.Adults + b.Stay.Children)
            },
            TodayArrivals = rows.Where(b => b.Status == "Confirmed").Select(b => new CommandCenterArrivalItem
            {
                BookingId = demo.NumericKey(b.Id),
                GuestName = $"{b.Stay.GuestName} ({b.Id})",
                RoomType = b.Stay.CategoryId,
                Status = b.Status,
                Adults = b.Stay.Adults,
                CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue)
            }).ToList(),
            TodayDepartures = inHouse.Select(b => new CommandCenterDepartureItem
            {
                CheckInId = demo.NumericKey(b.Id),
                GuestName = $"{b.Stay.GuestName} ({b.Id})",
                RoomName = string.Join(", ", b.AssignedRooms),
                BalanceDue = b.Balance / 100m,
                IsSettled = b.Balance == 0
            }).ToList(),
            FeatureSettings = new PropertyFeatureSettings()
        };
    }
}
