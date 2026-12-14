using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Audit
{
    public interface INightAuditService
    {
        Task<HotelBusinessDate> GetCurrentBusinessDateAsync();
        Task<NightAuditValidationResult> ValidatePreCloseAuditAsync(int? propertyId = null);
        
        Task<BusinessDateCloseSnapshot> ExecuteNightAuditCloseAsync(
            string actor,
            bool allowOverride = false,
            string? overrideReason = null,
            bool hasOverridePermission = false,
            int? propertyId = null);

        Task<List<BusinessDateCloseSnapshot>> GetHistoricalCloseSnapshotsAsync(int take = 30, int? propertyId = null);
    }

    public class NightAuditService : INightAuditService, IBusinessDateService
    {
        private readonly ApplicationDbContext _db;
        private readonly ILogger<NightAuditService> _logger;
        private readonly Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? _automationEngine;

        public NightAuditService(
            ApplicationDbContext db,
            ILogger<NightAuditService> logger,
            Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null)
        {
            _db = db;
            _logger = logger;
            _automationEngine = automationEngine;
        }

        public async Task<DateTime> GetBusinessDateAsync()
        {
            var entity = await GetCurrentBusinessDateAsync();
            return entity.CurrentBusinessDate.Date;
        }

        public async Task<HotelBusinessDate> GetCurrentBusinessDateAsync()
        {
            return await GetBusinessDateForPropertyAsync(1);
        }

        private async Task<HotelBusinessDate> GetBusinessDateForPropertyAsync(int propertyId)
        {
            var bizDate = await _db.HotelBusinessDates.FirstOrDefaultAsync(b => b.PropertyId == propertyId);
            if (bizDate == null)
            {
                bizDate = new HotelBusinessDate
                {
                    PropertyId = propertyId,
                    CurrentBusinessDate = DateTime.UtcNow.Date,
                    IsOpen = true,
                    OpenedAt = DateTime.UtcNow
                };
                _db.HotelBusinessDates.Add(bizDate);
                await _db.SaveChangesAsync();
            }
            return bizDate;
        }

        public async Task<NightAuditValidationResult> ValidatePreCloseAuditAsync(int? propertyId = null)
        {
            var bizDateEntity = await GetBusinessDateForPropertyAsync(propertyId ?? 1);
            var currentBizDate = bizDateEntity.CurrentBusinessDate.Date;
            var exceptions = new List<NightAuditExceptionItem>();

            // 1. Validate Open Departures: Guests due to depart on or before current business date who haven't checked out
            var departedCheckInIds = await _db.StayDepartures.Select(d => d.CheckInId).ToListAsync();
            var openDeparturesQuery = _db.CheckIns
                .Where(c => c.CheckOutDate.Date <= currentBizDate && !departedCheckInIds.Contains(c.Id));
            if (propertyId.HasValue)
            {
                openDeparturesQuery = openDeparturesQuery.Where(c => c.PropertyId == propertyId.Value);
            }
            var openDepartures = await openDeparturesQuery.ToListAsync();

            foreach (var od in openDepartures)
            {
                exceptions.Add(new NightAuditExceptionItem
                {
                    Severity = "Blocker",
                    Category = "OpenDepartures",
                    EntityType = "CheckIn",
                    EntityId = od.Id.ToString(),
                    Description = $"Guest {od.GuestName} (Room ID: {od.RoomId}) was scheduled to depart on {od.CheckOutDate:yyyy-MM-dd} but stay is still open."
                });
            }

            // 2. Validate Unsettled Guest Folios
            var openFoliosQuery = _db.Folios
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .Where(f => f.Status == FolioStatus.Open);
            if (propertyId.HasValue)
            {
                openFoliosQuery = openFoliosQuery.Where(f => _db.CheckIns.Any(c => c.Id == f.CheckInId && c.PropertyId == propertyId.Value));
            }
            var openFolios = await openFoliosQuery.ToListAsync();

            foreach (var folio in openFolios)
            {
                if (folio.OutstandingBalance > 0.01m)
                {
                    exceptions.Add(new NightAuditExceptionItem
                    {
                        Severity = "Warning",
                        Category = "UnsettledFolios",
                        EntityType = "Folio",
                        EntityId = folio.Id.ToString(),
                        Description = $"Folio #{folio.Id} ({folio.GuestName}, Room {folio.RoomName}) has an outstanding balance of {folio.OutstandingBalance:F2}."
                    });
                }
            }

            return new NightAuditValidationResult
            {
                Exceptions = exceptions
            };
        }

        public async Task<BusinessDateCloseSnapshot> ExecuteNightAuditCloseAsync(
            string actor,
            bool allowOverride = false,
            string? overrideReason = null,
            bool hasOverridePermission = false,
            int? propertyId = null)
        {
            var validation = await ValidatePreCloseAuditAsync(propertyId);
            var bizDateEntity = await GetBusinessDateForPropertyAsync(propertyId ?? 1);
            var currentBizDate = bizDateEntity.CurrentBusinessDate.Date;

            // Prevent accidental double rollover / close for the same business date and property
            var alreadyClosed = await _db.BusinessDateCloseSnapshots
                .AnyAsync(s => s.BusinessDate == currentBizDate && (!propertyId.HasValue || s.PropertyId == propertyId.Value));
            if (alreadyClosed)
            {
                throw new InvalidOperationException(
                    $"Night Audit has already been executed and sealed for business date {currentBizDate:yyyy-MM-dd}.");
            }

            bool isOverriding = false;
            if (!validation.CanCloseWithoutOverride)
            {
                // Guardrail 8 & 9: Night audit override require specific permission, actor, reason
                if (!allowOverride)
                {
                    throw new InvalidOperationException(
                        $"Night Audit for {currentBizDate:yyyy-MM-dd} cannot be closed due to {validation.BlockerCount} blocking exceptions. Review exception list.");
                }

                if (!hasOverridePermission)
                {
                    throw new InvalidOperationException(
                        "Night Audit override requires 'NightAudit.Override' permission.");
                }

                if (string.IsNullOrWhiteSpace(overrideReason))
                {
                    throw new ArgumentException("An explicit reason is required when overriding Night Audit blocking exceptions.", nameof(overrideReason));
                }

                isOverriding = true;
                _logger.LogWarning("Night Audit close overridden for {Date} by {Actor}. Reason: {Reason}. Exceptions: {Count}",
                    currentBizDate, actor, overrideReason, validation.Exceptions.Count);
            }

            // Calculate business date metrics
            var startOfDate = currentBizDate;
            var endOfDate = currentBizDate.AddDays(1);

            var folioItemsQuery = _db.FolioItems
                .Where(fi => !fi.IsVoided && fi.PostedAt >= startOfDate && fi.PostedAt < endOfDate);
            if (propertyId.HasValue)
            {
                folioItemsQuery = folioItemsQuery.Where(fi => _db.Folios.Any(f => f.Id == fi.FolioId && _db.CheckIns.Any(c => c.Id == f.CheckInId && c.PropertyId == propertyId.Value)));
            }
            var folioItemsToday = await folioItemsQuery.ToListAsync();

            decimal roomRevenue = folioItemsToday.Where(fi => fi.Type == FolioItemType.RoomCharge || fi.Type == FolioItemType.ExtraGuest).Sum(fi => fi.NetAmount);
            decimal fnbRevenue = folioItemsToday.Where(fi => fi.Type == FolioItemType.Food || fi.Type == FolioItemType.RoomService || fi.Type == FolioItemType.MiniBar).Sum(fi => fi.NetAmount);
            decimal spaRevenue = folioItemsToday.Where(fi => fi.Type == FolioItemType.Spa).Sum(fi => fi.NetAmount);
            decimal otherRevenue = folioItemsToday.Where(fi =>
                fi.Type != FolioItemType.RoomCharge &&
                fi.Type != FolioItemType.ExtraGuest &&
                fi.Type != FolioItemType.Food &&
                fi.Type != FolioItemType.RoomService &&
                fi.Type != FolioItemType.MiniBar &&
                fi.Type != FolioItemType.Spa).Sum(fi => fi.NetAmount);
            decimal taxes = folioItemsToday.Sum(fi => fi.TaxAmount);
            decimal grossRevenue = folioItemsToday.Sum(fi => fi.NetAmount);

            var paymentsQuery = _db.StayPayments
                .Where(p => p.Status == PaymentStatus.Settled &&
                    (p.SettledAt.HasValue ? (p.SettledAt.Value >= startOfDate && p.SettledAt.Value < endOfDate) : (p.CreatedAt >= startOfDate && p.CreatedAt < endOfDate)));
            if (propertyId.HasValue)
            {
                paymentsQuery = paymentsQuery.Where(p => _db.CheckIns.Any(c => c.Id == p.CheckInId && c.PropertyId == propertyId.Value));
            }
            var paymentsToday = await paymentsQuery.ToListAsync();

            decimal paymentsCollected = paymentsToday.Where(p => p.Method != PaymentMethod.CityLedger).Sum(p => p.Amount);
            decimal cityLedgerTransferred = paymentsToday.Where(p => p.Method == PaymentMethod.CityLedger).Sum(p => p.Amount);

            int totalRoomsCount = propertyId.HasValue
                ? await _db.Room.CountAsync(r => r.PropertyId == propertyId.Value)
                : await _db.Room.CountAsync();
            var departedCheckInIds = await _db.StayDepartures.Select(d => d.CheckInId).ToListAsync();
            var activeStaysQuery = _db.CheckIns
                .Where(c => !departedCheckInIds.Contains(c.Id) && c.CheckInDate.Date <= currentBizDate);
            if (propertyId.HasValue)
            {
                activeStaysQuery = activeStaysQuery.Where(c => c.PropertyId == propertyId.Value);
            }
            var activeStays = await activeStaysQuery.ToListAsync();
            int occupiedRooms = activeStays.Count;
            decimal occupancyPercent = totalRoomsCount > 0 ? Math.Round(((decimal)occupiedRooms / totalRoomsCount) * 100m, 2) : 0m;
            decimal adr = occupiedRooms > 0 ? Math.Round(roomRevenue / Math.Max(1, occupiedRooms), 2) : 0m;
            decimal revPar = totalRoomsCount > 0 ? Math.Round(roomRevenue / Math.Max(1, totalRoomsCount), 2) : 0m;

            // Guardrail 6: Immutable BusinessDateCloseSnapshot
            var snapshot = new BusinessDateCloseSnapshot
            {
                PropertyId = propertyId ?? 1,
                BusinessDate = currentBizDate,
                ClosedAtUtc = DateTime.UtcNow,
                ClosedByStaff = actor,
                WasOverridden = isOverriding,
                OverrideApprover = isOverriding ? actor : string.Empty,
                OverrideReason = isOverriding ? overrideReason! : string.Empty,
                TotalRoomRevenue = roomRevenue,
                TotalFoodRevenue = fnbRevenue,
                TotalSpaRevenue = spaRevenue,
                TotalOtherRevenue = otherRevenue,
                TotalGrossRevenue = grossRevenue,
                TotalTaxes = taxes,
                TotalPaymentsCollected = paymentsCollected,
                CashCollected = paymentsToday.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount),
                CardCollected = paymentsToday.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.Amount),
                UpiCollected = paymentsToday.Where(p => p.Method == PaymentMethod.UPI).Sum(p => p.Amount),
                CityLedgerTransferred = cityLedgerTransferred,
                TotalLedgerBalanceOutstanding = 0m,
                TotalArOutstanding = (await _db.CityLedgerInvoices
                    .Where(i => i.Status != "Paid" && (!propertyId.HasValue || i.PropertyId == propertyId.Value))
                    .Select(i => i.OutstandingBalance)
                    .ToListAsync()).Sum(),
                TotalRoomsCount = totalRoomsCount,
                OccupiedRoomsCount = occupiedRooms,
                OccupancyPercent = occupancyPercent,
                ADR = adr,
                RevPAR = revPar,
                ExceptionsSummaryJson = JsonSerializer.Serialize(validation.Exceptions),
                IsImmutable = true
            };

            _db.BusinessDateCloseSnapshots.Add(snapshot);

            // Guardrail 7: Night Audit advances BusinessDate only after validation succeeds or authorized override
            bizDateEntity.CurrentBusinessDate = bizDateEntity.CurrentBusinessDate.Date.AddDays(1);
            bizDateEntity.LastClosedAt = DateTime.UtcNow;
            bizDateEntity.LastClosedBy = actor;
            _db.HotelAuditLogs.Add(new HotelAuditLog
            {
                EntityName = nameof(BusinessDateCloseSnapshot),
                EntityId = currentBizDate.ToString("yyyyMMdd"),
                Action = "NightAuditClosed",
                Actor = actor,
                Timestamp = DateTime.UtcNow,
                Channel = AuditChannel.ManagerApp,
                DetailsJson = JsonSerializer.Serialize(new
                {
                    BusinessDate = currentBizDate.ToString("yyyy-MM-dd"),
                    NextBusinessDate = bizDateEntity.CurrentBusinessDate.ToString("yyyy-MM-dd"),
                    GrossRevenue = grossRevenue,
                    PaymentsCollected = paymentsCollected,
                    WasOverridden = isOverriding,
                    Actor = actor
                })
            });

            await _db.SaveChangesAsync();

            if (_automationEngine != null)
            {
                try
                {
                    await _automationEngine.PublishAsync(
                        AutomationEventTypes.NightAuditCompleted,
                        nameof(BusinessDateCloseSnapshot),
                        snapshot.Id.ToString(),
                        new
                        {
                            BusinessDate = snapshot.BusinessDate.ToString("yyyy-MM-dd"),
                            NextBusinessDate = bizDateEntity.CurrentBusinessDate.ToString("yyyy-MM-dd"),
                            GrossRevenue = snapshot.TotalGrossRevenue,
                            PaymentsCollected = snapshot.TotalPaymentsCollected,
                            WasOverridden = snapshot.WasOverridden
                        },
                        propertyId ?? 1,
                        actor);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to publish NightAuditCompleted automation event for {BusinessDate}.", snapshot.BusinessDate);
                }
            }

            _logger.LogInformation("Night Audit close completed for {OldDate}. New Hotel Business Date is now {NewDate}. Closed by {Actor}",
                snapshot.BusinessDate, bizDateEntity.CurrentBusinessDate, actor);

            return snapshot;
        }

        public async Task<List<BusinessDateCloseSnapshot>> GetHistoricalCloseSnapshotsAsync(int take = 30, int? propertyId = null)
        {
            var q = _db.BusinessDateCloseSnapshots.AsQueryable();
            if (propertyId.HasValue)
            {
                q = q.Where(s => s.PropertyId == propertyId.Value);
            }
            return await q
                .OrderByDescending(s => s.BusinessDate)
                .Take(take)
                .ToListAsync();
        }
    }
}
