using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Events
{
    public interface IEventMasterFolioService
    {
        Task<EventMasterAccount> CreateMasterAccountAsync(int propertyId, string accountName, string organizerName, string organizerEmail, string organizerPhone);
        Task<EventFolio> GetOrCreateEventFolioAsync(int propertyId, int eventMasterAccountId, string eventName);
        
        Task<EventDeposit> RecordDepositReceivedAsync(
            int propertyId,
            int eventMasterAccountId,
            int? eventFolioId,
            decimal amount,
            string paymentMethod,
            string transactionReference,
            string receivedBy,
            string idempotencyKey);

        Task<EventDeposit> ApplyDepositToSettlementAsync(int propertyId, int depositId, string actor);
        Task<EventDeposit> RefundDepositAsync(int propertyId, int depositId, string reason, string actor);
        Task<EventDeposit> ForfeitDepositAsync(int propertyId, int depositId, string authorizedBy, string reason);

        Task<EventFolioItem> PostEventChargeAsync(
            int propertyId,
            int eventFolioId,
            string chargeCategory,
            string description,
            int quantity,
            decimal unitPrice,
            string postedBy,
            string idempotencyKey);

        Task<EventFolioSummary> GetEventFolioSummaryAsync(int propertyId, int eventFolioId);
    }

    public class EventFolioSummary
    {
        public int EventFolioId { get; set; }
        public string EventName { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public decimal TotalCharges { get; set; }
        public decimal TotalTax { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal TotalDepositsReceived { get; set; }
        public decimal DepositsApplied { get; set; }
        public decimal DepositsHeldAsLiability { get; set; }
        public decimal DepositsRefunded { get; set; }
        public decimal DepositsForfeited { get; set; }
        public decimal BalanceDue { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    public class EventMasterFolioService : IEventMasterFolioService
    {
        private readonly ApplicationDbContext _db;
        private readonly PropertyConfigurationService _configService;
        private readonly TaxService _taxService;
        private readonly ILogger<EventMasterFolioService> _logger;

        public EventMasterFolioService(
            ApplicationDbContext db,
            PropertyConfigurationService configService,
            TaxService taxService,
            ILogger<EventMasterFolioService> logger)
        {
            _db = db;
            _configService = configService;
            _taxService = taxService;
            _logger = logger;
        }

        private async Task EnsureEventsEnabledAsync(int propertyId)
        {
            if (propertyId <= 0)
                throw new ArgumentOutOfRangeException(nameof(propertyId));
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId) &&
                !await _configService.IsFeatureEnabledAsync(p => p.EnableMiceModule, propertyId))
                throw new InvalidOperationException("Events/Banquets module is currently disabled by property configuration.");
        }

        public async Task<EventMasterAccount> CreateMasterAccountAsync(int propertyId, string accountName, string organizerName, string organizerEmail, string organizerPhone)
        {
            await EnsureEventsEnabledAsync(propertyId);

            var account = new EventMasterAccount
            {
                PropertyId = propertyId,
                AccountName = accountName,
                OrganizerName = organizerName,
                OrganizerEmail = organizerEmail,
                OrganizerPhone = organizerPhone,
                Status = "Active",
                CreatedAt = DateTime.UtcNow
            };

            _db.EventMasterAccounts.Add(account);
            await _db.SaveChangesAsync();

            return account;
        }

        public async Task<EventFolio> GetOrCreateEventFolioAsync(int propertyId, int eventMasterAccountId, string eventName)
        {
            await EnsureEventsEnabledAsync(propertyId);

            var account = await _db.EventMasterAccounts.FirstOrDefaultAsync(a => a.Id == eventMasterAccountId && a.PropertyId == propertyId);
            if (account == null)
                throw new KeyNotFoundException($"EventMasterAccount {eventMasterAccountId} not found.");

            var existing = await _db.EventFolios
                .Include(f => f.Items)
                .Include(f => f.Deposits)
                .FirstOrDefaultAsync(f => f.EventMasterAccountId == eventMasterAccountId &&
                    f.EventName == eventName && f.Status == "Open");

            if (existing != null)
                return existing;

            var folio = new EventFolio
            {
                EventMasterAccountId = eventMasterAccountId,
                EventName = eventName,
                Status = "Open",
                OpenedAt = DateTime.UtcNow,
                Currency = "INR"
            };

            _db.EventFolios.Add(folio);
            await _db.SaveChangesAsync();

            return folio;
        }

        public async Task<EventDeposit> RecordDepositReceivedAsync(
            int propertyId,
            int eventMasterAccountId,
            int? eventFolioId,
            decimal amount,
            string paymentMethod,
            string transactionReference,
            string receivedBy,
            string idempotencyKey)
        {
            await EnsureEventsEnabledAsync(propertyId);

            if (amount <= 0)
                throw new ArgumentException("Deposit amount must be strictly positive.", nameof(amount));

            if (!await _db.EventMasterAccounts.AnyAsync(a => a.Id == eventMasterAccountId && a.PropertyId == propertyId))
                throw new KeyNotFoundException($"EventMasterAccount {eventMasterAccountId} not found.");
            if (eventFolioId.HasValue && !await _db.EventFolios.AnyAsync(f =>
                    f.Id == eventFolioId.Value && f.EventMasterAccountId == eventMasterAccountId))
                throw new KeyNotFoundException($"Event folio {eventFolioId.Value} not found for this account.");

            // Guardrail 15: Financial Idempotency
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var existing = await _db.EventDeposits.FirstOrDefaultAsync(d => d.IdempotencyKey == idempotencyKey &&
                    _db.EventMasterAccounts.Any(a => a.Id == d.EventMasterAccountId && a.PropertyId == propertyId));
                if (existing != null)
                {
                    if (existing.EventMasterAccountId != eventMasterAccountId || existing.EventFolioId != eventFolioId ||
                        existing.Amount != amount || existing.PaymentMethod != paymentMethod ||
                        existing.TransactionReference != transactionReference)
                        throw new InvalidOperationException("Deposit idempotency key is already used for another transaction.");
                    return existing;
                }
            }

            // Guardrail 5: Deposits tracked as unearned liability, NOT recognized revenue
            var deposit = new EventDeposit
            {
                EventMasterAccountId = eventMasterAccountId,
                EventFolioId = eventFolioId,
                Amount = amount,
                PaymentMethod = paymentMethod,
                TransactionReference = transactionReference,
                ReceivedAt = DateTime.UtcNow,
                ReceivedBy = receivedBy,
                Status = "DepositReceived", // DepositReceived, AppliedToFinalSettlement, Refunded, Forfeited
                IdempotencyKey = idempotencyKey
            };

            _db.EventDeposits.Add(deposit);
            await _db.SaveChangesAsync();

            _logger.LogInformation("Recorded event deposit {Amount} on master account {AccountId} (held as liability)",
                amount, eventMasterAccountId);

            return deposit;
        }

        public async Task<EventDeposit> ApplyDepositToSettlementAsync(int propertyId, int depositId, string actor)
        {
            var deposit = await _db.EventDeposits.FirstOrDefaultAsync(d => d.Id == depositId &&
                _db.EventMasterAccounts.Any(a => a.Id == d.EventMasterAccountId && a.PropertyId == propertyId));
            if (deposit == null)
                throw new KeyNotFoundException($"Deposit {depositId} not found.");

            if (deposit.Status != "DepositReceived")
                throw new InvalidOperationException($"Deposit cannot be applied because its status is '{deposit.Status}'.");

            deposit.Status = "AppliedToFinalSettlement";
            deposit.StatusChangedAt = DateTime.UtcNow;
            deposit.StatusChangedBy = actor;

            await _db.SaveChangesAsync();

            _logger.LogInformation("Applied event deposit {Id} ({Amount}) to final settlement by {Actor}",
                deposit.Id, deposit.Amount, actor);

            return deposit;
        }

        public async Task<EventDeposit> RefundDepositAsync(int propertyId, int depositId, string reason, string actor)
        {
            var deposit = await _db.EventDeposits.FirstOrDefaultAsync(d => d.Id == depositId &&
                _db.EventMasterAccounts.Any(a => a.Id == d.EventMasterAccountId && a.PropertyId == propertyId));
            if (deposit == null)
                throw new KeyNotFoundException($"Deposit {depositId} not found.");

            if (deposit.Status != "DepositReceived")
                throw new InvalidOperationException($"Deposit cannot be refunded because its status is '{deposit.Status}'.");

            deposit.Status = "Refunded";
            deposit.StatusReason = reason;
            deposit.StatusChangedAt = DateTime.UtcNow;
            deposit.StatusChangedBy = actor;

            await _db.SaveChangesAsync();

            _logger.LogInformation("Refunded event deposit {Id} ({Amount}) by {Actor}. Reason: {Reason}",
                deposit.Id, deposit.Amount, actor, reason);

            return deposit;
        }

        public async Task<EventDeposit> ForfeitDepositAsync(int propertyId, int depositId, string authorizedBy, string reason)
        {
            var deposit = await _db.EventDeposits.FirstOrDefaultAsync(d => d.Id == depositId &&
                _db.EventMasterAccounts.Any(a => a.Id == d.EventMasterAccountId && a.PropertyId == propertyId));
            if (deposit == null)
                throw new KeyNotFoundException($"Deposit {depositId} not found.");

            if (deposit.Status != "DepositReceived")
                throw new InvalidOperationException($"Deposit cannot be forfeited because its status is '{deposit.Status}'.");

            deposit.Status = "Forfeited";
            deposit.StatusReason = reason;
            deposit.StatusChangedAt = DateTime.UtcNow;
            deposit.StatusChangedBy = authorizedBy;

            await _db.SaveChangesAsync();

            _logger.LogInformation("Forfeited event deposit {Id} ({Amount}) authorized by {Actor}. Reason: {Reason}",
                deposit.Id, deposit.Amount, authorizedBy, reason);

            return deposit;
        }

        public async Task<EventFolioItem> PostEventChargeAsync(
            int propertyId,
            int eventFolioId,
            string chargeCategory,
            string description,
            int quantity,
            decimal unitPrice,
            string postedBy,
            string idempotencyKey)
        {
            await EnsureEventsEnabledAsync(propertyId);

            if (unitPrice < 0)
                throw new ArgumentException("Unit price must be non-negative.", nameof(unitPrice));

            if (quantity <= 0)
                quantity = 1;

            var folio = await _db.EventFolios.FirstOrDefaultAsync(f => f.Id == eventFolioId &&
                _db.EventMasterAccounts.Any(a => a.Id == f.EventMasterAccountId && a.PropertyId == propertyId));
            if (folio == null)
                throw new KeyNotFoundException($"Event folio {eventFolioId} not found.");

            if (folio.Status == "Closed")
                throw new InvalidOperationException("Cannot post charges to a closed event folio.");

            // Guardrail 15: Financial Idempotency
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var existing = await _db.EventFolioItems.FirstOrDefaultAsync(i => i.IdempotencyKey == idempotencyKey &&
                    _db.EventFolios.Any(f => f.Id == i.EventFolioId &&
                        _db.EventMasterAccounts.Any(a => a.Id == f.EventMasterAccountId && a.PropertyId == propertyId)));
                if (existing != null)
                {
                    if (existing.EventFolioId != eventFolioId || existing.ChargeCategory != chargeCategory ||
                        existing.Description != description || existing.Quantity != quantity || existing.UnitPrice != unitPrice)
                        throw new InvalidOperationException("Charge idempotency key is already used for another transaction.");
                    return existing;
                }
            }

            decimal subtotal = unitPrice * quantity;
            var taxBreakdown = chargeCategory == "FoodAndBeverage"
                ? _taxService.CalculateFoodTax(subtotal)
                : _taxService.CalculateServiceTax(subtotal);
            decimal taxAmount = taxBreakdown.TotalTax;
            decimal netAmount = subtotal + taxAmount;

            var item = new EventFolioItem
            {
                EventFolioId = eventFolioId,
                ChargeCategory = chargeCategory,
                Description = description,
                Quantity = quantity,
                UnitPrice = unitPrice,
                TaxAmount = taxAmount,
                DiscountAmount = 0m,
                NetAmount = netAmount,
                IdempotencyKey = idempotencyKey,
                PostedAt = DateTime.UtcNow,
                PostedBy = postedBy,
                IsVoided = false
            };

            _db.EventFolioItems.Add(item);
            await _db.SaveChangesAsync();

            _logger.LogInformation("Posted event charge {Category} ({Desc}) {Net} to folio {FolioId} by {Actor}",
                chargeCategory, description, netAmount, eventFolioId, postedBy);

            return item;
        }

        public async Task<EventFolioSummary> GetEventFolioSummaryAsync(int propertyId, int eventFolioId)
        {
            var folio = await _db.EventFolios
                .Include(f => f.Items)
                .Include(f => f.Deposits)
                .FirstOrDefaultAsync(f => f.Id == eventFolioId &&
                    _db.EventMasterAccounts.Any(a => a.Id == f.EventMasterAccountId && a.PropertyId == propertyId));

            if (folio == null)
                throw new KeyNotFoundException($"Event folio {eventFolioId} not found.");

            var masterAccount = await _db.EventMasterAccounts.FirstAsync(a =>
                a.Id == folio.EventMasterAccountId && a.PropertyId == propertyId);

            var deposits = await _db.EventDeposits
                .Where(d => d.EventMasterAccountId == folio.EventMasterAccountId && d.EventFolioId == folio.Id)
                .ToListAsync();

            decimal depReceived = deposits.Where(d => d.Status == "DepositReceived").Sum(d => d.Amount);
            decimal depApplied = deposits.Where(d => d.Status == "AppliedToFinalSettlement").Sum(d => d.Amount);
            decimal depRefunded = deposits.Where(d => d.Status == "Refunded").Sum(d => d.Amount);
            decimal depForfeited = deposits.Where(d => d.Status == "Forfeited").Sum(d => d.Amount);

            return new EventFolioSummary
            {
                EventFolioId = folio.Id,
                EventName = folio.EventName,
                AccountName = masterAccount.AccountName,
                TotalCharges = folio.TotalCharges,
                TotalTax = folio.TotalTax,
                GrandTotal = folio.GrandTotal,
                TotalDepositsReceived = deposits.Sum(d => d.Amount),
                DepositsApplied = depApplied,
                DepositsHeldAsLiability = depReceived,
                DepositsRefunded = depRefunded,
                DepositsForfeited = depForfeited,
                BalanceDue = Math.Max(0, folio.GrandTotal - depApplied),
                Status = folio.Status
            };
        }
    }
}
