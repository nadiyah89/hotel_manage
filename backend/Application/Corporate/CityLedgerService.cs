using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Corporate
{
    public interface ICityLedgerService
    {
        Task<CityLedgerTransferResult> TransferFolioBalanceToCityLedgerAsync(
            int folioId,
            int corporateAccountId,
            decimal transferAmount,
            string actor,
            string authorizationReason,
            string? idempotencyKey = null,
            bool hasOverridePermission = false,
            string? overrideReason = null,
            int? propertyId = null);

        Task<CityLedgerPaymentResult> PostCityLedgerPaymentAsync(
            int arInvoiceId,
            decimal paymentAmount,
            string paymentMethod,
            string paymentReference,
            string actor,
            string? idempotencyKey = null,
            int? propertyId = null);

        Task<List<CityLedgerInvoice>> GetOutstandingInvoicesAsync(int? corporateAccountId = null, int? propertyId = null);
        Task<CorporateCreditStatus> GetCorporateCreditStatusAsync(int corporateAccountId, int? propertyId = null);
    }

    public class CityLedgerTransferResult
    {
        public bool Success { get; set; }
        public string TransferReference { get; set; } = string.Empty;
        public int SourceFolioId { get; set; }
        public int CorporateAccountId { get; set; }
        public string ArInvoiceNumber { get; set; } = string.Empty;
        public decimal TransferredAmount { get; set; }
        public decimal RemainingFolioBalance { get; set; }
        public decimal NewCorporateOutstandingBalance { get; set; }
        public bool IsCreditLimitOverride { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class CityLedgerPaymentResult
    {
        public bool Success { get; set; }
        public int ArInvoiceId { get; set; }
        public decimal AmountPaid { get; set; }
        public decimal RemainingInvoiceBalance { get; set; }
        public decimal NewCorporateOutstandingBalance { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    public class CorporateCreditStatus
    {
        public int CorporateAccountId { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public decimal CreditLimit { get; set; }
        public decimal CurrentOutstandingBalance { get; set; }
        public decimal AvailableCredit => Math.Max(0m, CreditLimit - CurrentOutstandingBalance);
        public decimal CreditExposurePercentage => CreditLimit > 0 ? Math.Round((CurrentOutstandingBalance / CreditLimit) * 100m, 2) : 0m;
        public bool IsOverdue { get; set; }
        public decimal OverdueAmount { get; set; }
        public int OverdueInvoicesCount { get; set; }
    }

    public class CityLedgerService : ICityLedgerService
    {
        private readonly ApplicationDbContext _db;
        private readonly PropertyConfigurationService _configService;
        private readonly ILogger<CityLedgerService> _logger;

        public CityLedgerService(
            ApplicationDbContext db,
            PropertyConfigurationService configService,
            ILogger<CityLedgerService> logger)
        {
            _db = db;
            _configService = configService;
            _logger = logger;
        }

        public async Task<CityLedgerTransferResult> TransferFolioBalanceToCityLedgerAsync(
            int folioId,
            int corporateAccountId,
            decimal transferAmount,
            string actor,
            string authorizationReason,
            string? idempotencyKey = null,
            bool hasOverridePermission = false,
            string? overrideReason = null,
            int? propertyId = null)
        {
            var targetPropertyId = propertyId ?? 1;
            // Guardrail 16: Module Disable Enforcement
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableCorporateAccounts, targetPropertyId))
                throw new InvalidOperationException("Corporate accounts/City Ledger module is currently disabled by property configuration.");

            if (transferAmount <= 0)
                throw new ArgumentException("Transfer amount must be strictly positive.", nameof(transferAmount));

            // Guardrail 15: Financial Idempotency
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var existingTransfer = await _db.CityLedgerTransferRecords
                    .FirstOrDefaultAsync(t => t.IdempotencyKey == idempotencyKey &&
                        t.PropertyId == targetPropertyId);

                if (existingTransfer != null)
                {
                    var corpExisting = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                        c.Id == existingTransfer.CorporateAccountId &&
                        c.PropertyId == targetPropertyId);
                    var folExisting = await _db.Folios
                        .Include(f => f.Items)
                        .Include(f => f.Payments)
                        .FirstOrDefaultAsync(f => f.Id == existingTransfer.SourceFolioId &&
                            _db.CheckIns.Any(c => c.Id == f.CheckInId && c.PropertyId == targetPropertyId));
                    return new CityLedgerTransferResult
                    {
                        Success = true,
                        TransferReference = existingTransfer.Id.ToString(),
                        SourceFolioId = existingTransfer.SourceFolioId,
                        CorporateAccountId = existingTransfer.CorporateAccountId,
                        ArInvoiceNumber = existingTransfer.ArInvoiceNumber,
                        TransferredAmount = existingTransfer.TransferredAmount,
                        RemainingFolioBalance = folExisting?.OutstandingBalance ?? 0m,
                        NewCorporateOutstandingBalance = corpExisting?.CurrentOutstandingArBalance ?? 0m,
                        IsCreditLimitOverride = existingTransfer.WasCreditLimitOverridden,
                        Message = "Transfer previously executed (idempotent replay)."
                    };
                }
            }

            var folio = await _db.Folios
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .FirstOrDefaultAsync(f => f.Id == folioId &&
                    _db.CheckIns.Any(c => c.Id == f.CheckInId && c.PropertyId == targetPropertyId));

            if (folio == null)
                throw new KeyNotFoundException($"Source Folio {folioId} not found.");

            if (folio.OutstandingBalance < transferAmount)
            {
                throw new InvalidOperationException(
                    $"Cannot transfer {transferAmount} to City Ledger because folio outstanding balance is only {folio.OutstandingBalance}.");
            }

            var corporateAccount = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                c.Id == corporateAccountId && c.PropertyId == targetPropertyId);
            if (corporateAccount == null)
                throw new KeyNotFoundException($"Corporate account {corporateAccountId} not found.");

            if (corporateAccount.AccountStatus != "Active")
            {
                throw new InvalidOperationException(
                    $"Corporate account {corporateAccount.CompanyName} is not in Active status (current status: {corporateAccount.AccountStatus}).");
            }

            // Guardrail 3: CORPORATE CREDIT LIMIT OVERRIDE
            // If transfer exceeds configured credit limit, default behavior = BLOCK.
            decimal newCorporateBalance = corporateAccount.CurrentOutstandingArBalance + transferAmount;
            bool isCreditLimitExceeded = newCorporateBalance > corporateAccount.CreditLimit;
            bool isOverrideApplied = false;

            if (isCreditLimitExceeded)
            {
                if (!hasOverridePermission)
                {
                    throw new InvalidOperationException(
                        $"City Ledger transfer of {transferAmount} exceeds corporate credit limit. " +
                        $"Credit Limit: {corporateAccount.CreditLimit}, Current Balance: {corporateAccount.CurrentOutstandingArBalance}, " +
                        $"Projected Balance: {newCorporateBalance}. Requires 'CorporateCredit.Override' permission.");
                }

                if (string.IsNullOrWhiteSpace(overrideReason))
                {
                    throw new ArgumentException("An explicit reason is required when overriding corporate credit limit.", nameof(overrideReason));
                }

                isOverrideApplied = true;
                _logger.LogWarning("Corporate credit limit overridden for account {Company} by {Actor}. Reason: {Reason}. Approved Amount: {Amount}",
                    corporateAccount.CompanyName, actor, overrideReason, transferAmount);
            }

            // Calculate AR invoice due date per corporate account policy (Guardrail 1)
            var invoiceDate = DateTime.UtcNow;
            var dueDate = invoiceDate.AddDays(corporateAccount.PaymentTermDays);
            var arInvoiceNumber = $"AR-{invoiceDate:yyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

            // Create City Ledger AR Invoice
            var arInvoice = new CityLedgerInvoice
            {
                PropertyId = targetPropertyId,
                CorporateAccountId = corporateAccountId,
                CompanyName = corporateAccount.CompanyName,
                InvoiceNumber = arInvoiceNumber,
                InvoiceDate = invoiceDate,
                DueDate = dueDate,
                TotalAmount = transferAmount,
                AmountPaid = 0m,
                Status = "Unpaid",
                SourceFolioId = folioId
            };

            _db.CityLedgerInvoices.Add(arInvoice);

            // Guardrail 2: Explicit auditable transfer transaction linking all entities
            var transferRecord = new CityLedgerTransferRecord
            {
                PropertyId = targetPropertyId,
                SourceFolioId = folioId,
                StayId = folio.CheckInId,
                GuestName = folio.GuestName,
                CorporateAccountId = corporateAccountId,
                CompanyName = corporateAccount.CompanyName,
                TransferredAmount = transferAmount,
                TransferDate = invoiceDate,
                AuthorizedBy = actor,
                AuthorizationReason = authorizationReason,
                WasCreditLimitOverridden = isOverrideApplied,
                OverrideApprover = isOverrideApplied ? actor : string.Empty,
                OverrideReason = isOverrideApplied ? overrideReason! : string.Empty,
                ArInvoiceNumber = arInvoiceNumber,
                Status = "Transferred",
                IdempotencyKey = idempotencyKey ?? string.Empty
            };

            _db.CityLedgerTransferRecords.Add(transferRecord);

            // Guardrail 2: The guest folio must show an explicit CityLedger settlement entry.
            var settlementPayment = new StayPayment
            {
                CheckInId = folio.CheckInId,
                FolioId = folio.Id,
                Amount = transferAmount,
                Method = PaymentMethod.CityLedger,
                Reference = arInvoiceNumber,
                Status = PaymentStatus.Settled,
                RecordedBy = actor,
                CreatedAt = invoiceDate,
                SettledAt = invoiceDate,
                Notes = $"Settlement via City Ledger transfer to {corporateAccount.CompanyName}. AR Invoice: {arInvoiceNumber}",
                IdempotencyKey = idempotencyKey != null ? $"CLT-SETTLE-{idempotencyKey}" : null
            };

            folio.Payments.Add(settlementPayment);
            folio.ConcurrencyToken = Guid.NewGuid().ToString("N");

            // Guardrail 2: Corporate AR shows corresponding debit
            corporateAccount.CurrentOutstandingArBalance += transferAmount;

            await _db.SaveChangesAsync();

            _logger.LogInformation("Traceable City Ledger transfer {Ref} completed: Folio {FolioId} -> Corp {CorpId}, Amount: {Amount}",
                arInvoiceNumber, folioId, corporateAccountId, transferAmount);

            return new CityLedgerTransferResult
            {
                Success = true,
                TransferReference = transferRecord.Id.ToString(),
                SourceFolioId = folioId,
                CorporateAccountId = corporateAccountId,
                ArInvoiceNumber = arInvoiceNumber,
                TransferredAmount = transferAmount,
                RemainingFolioBalance = folio.OutstandingBalance,
                NewCorporateOutstandingBalance = corporateAccount.CurrentOutstandingArBalance,
                IsCreditLimitOverride = isOverrideApplied,
                Message = "City Ledger transfer successfully posted and reconciled."
            };
        }

        public async Task<CityLedgerPaymentResult> PostCityLedgerPaymentAsync(
            int arInvoiceId,
            decimal paymentAmount,
            string paymentMethod,
            string paymentReference,
            string actor,
            string? idempotencyKey = null,
            int? propertyId = null)
        {
            var targetPropertyId = propertyId ?? 1;
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableCorporateAccounts, targetPropertyId))
                throw new InvalidOperationException("Corporate accounts/City Ledger module is currently disabled by property configuration.");

            if (paymentAmount <= 0)
                throw new ArgumentException("Payment amount must be strictly positive.", nameof(paymentAmount));

            var invoice = await _db.CityLedgerInvoices.FirstOrDefaultAsync(i =>
                i.Id == arInvoiceId && i.PropertyId == targetPropertyId);
            if (invoice == null)
                throw new KeyNotFoundException($"City Ledger invoice {arInvoiceId} not found.");

            if (invoice.OutstandingBalance <= 0)
                throw new InvalidOperationException($"Invoice {invoice.InvoiceNumber} is already fully paid.");

            if (paymentAmount > invoice.OutstandingBalance)
            {
                throw new ArgumentException($"Payment amount {paymentAmount} cannot exceed invoice outstanding balance {invoice.OutstandingBalance}.");
            }

            invoice.AmountPaid += paymentAmount;

            if (invoice.OutstandingBalance <= 0.01m)
            {
                invoice.Status = "Paid";
            }
            else
            {
                invoice.Status = "PartiallyPaid";
            }

            var corporateAccount = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                c.Id == invoice.CorporateAccountId && c.PropertyId == targetPropertyId);
            if (corporateAccount != null)
            {
                corporateAccount.CurrentOutstandingArBalance -= paymentAmount;
            }

            await _db.SaveChangesAsync();

            _logger.LogInformation("Posted AR payment {Amount} on invoice {InvNumber} by {Actor}. Remaining: {Rem}",
                paymentAmount, invoice.InvoiceNumber, actor, invoice.OutstandingBalance);

            return new CityLedgerPaymentResult
            {
                Success = true,
                ArInvoiceId = arInvoiceId,
                AmountPaid = paymentAmount,
                RemainingInvoiceBalance = invoice.OutstandingBalance,
                NewCorporateOutstandingBalance = corporateAccount?.CurrentOutstandingArBalance ?? 0m,
                Status = invoice.Status
            };
        }

        public async Task<List<CityLedgerInvoice>> GetOutstandingInvoicesAsync(int? corporateAccountId = null, int? propertyId = null)
        {
            var query = _db.CityLedgerInvoices.Where(i => i.Status != "Paid");

            if (propertyId.HasValue)
            {
                query = query.Where(i => i.PropertyId == propertyId.Value);
            }

            if (corporateAccountId.HasValue)
            {
                query = query.Where(i => i.CorporateAccountId == corporateAccountId.Value);
            }

            return await query.OrderBy(i => i.DueDate).ToListAsync();
        }

        public async Task<CorporateCreditStatus> GetCorporateCreditStatusAsync(int corporateAccountId, int? propertyId = null)
        {
            var account = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                c.Id == corporateAccountId && (!propertyId.HasValue || c.PropertyId == propertyId.Value));
            if (account == null)
                throw new KeyNotFoundException($"Corporate account {corporateAccountId} not found.");

            var now = DateTime.UtcNow;
            var overdueInvoices = await _db.CityLedgerInvoices
                .Where(i => i.CorporateAccountId == corporateAccountId &&
                            (!propertyId.HasValue || i.PropertyId == propertyId.Value) &&
                            i.Status != "Paid" && i.DueDate < now)
                .ToListAsync();

            decimal overdueAmount = overdueInvoices.Sum(i => i.OutstandingBalance);

            return new CorporateCreditStatus
            {
                CorporateAccountId = account.Id,
                CompanyName = account.CompanyName,
                CreditLimit = account.CreditLimit,
                CurrentOutstandingBalance = account.CurrentOutstandingArBalance,
                IsOverdue = overdueInvoices.Count > 0,
                OverdueAmount = overdueAmount,
                OverdueInvoicesCount = overdueInvoices.Count
            };
        }
    }
}
