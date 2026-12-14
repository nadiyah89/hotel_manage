using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Corporate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Corporate
{
    public interface ICorporateAccountService
    {
        Task<CorporateAccount> CreateAccountAsync(
            string companyName,
            string registrationOrTaxId,
            string billingAddress,
            decimal creditLimit,
            int paymentTermDays = 30,
            string dueDatePolicy = "FromInvoiceDate",
            string primaryContactName = "",
            string primaryContactEmail = "",
            string primaryContactPhone = "",
            int? propertyId = null);

        Task<CorporateAccount> UpdateCreditTermsAsync(
            int corporateAccountId,
            decimal newCreditLimit,
            int newPaymentTermDays,
            string newDueDatePolicy,
            string actor,
            string reason,
            int? propertyId = null);

        Task<CorporateContractedRate> AddContractedRateAsync(
            int corporateAccountId,
            string roomType,
            decimal contractedNightlyRate,
            DateTime startDate,
            DateTime endDate,
            string blackoutDatesSummary = "",
            int? propertyId = null);

        Task<decimal?> GetContractedRateAsync(int corporateAccountId, string roomType, DateTime stayDate, int? propertyId = null);

        Task<List<CorporateAccount>> GetAllAccountsAsync(int? propertyId = null);
        Task<CorporateAccount?> GetAccountByIdAsync(int corporateAccountId, int? propertyId = null);
    }

    public class CorporateAccountService : ICorporateAccountService
    {
        private readonly ApplicationDbContext _db;
        private readonly PropertyConfigurationService _configService;
        private readonly ILogger<CorporateAccountService> _logger;

        public CorporateAccountService(
            ApplicationDbContext db,
            PropertyConfigurationService configService,
            ILogger<CorporateAccountService> logger)
        {
            _db = db;
            _configService = configService;
            _logger = logger;
        }

        public async Task<CorporateAccount> CreateAccountAsync(
            string companyName,
            string registrationOrTaxId,
            string billingAddress,
            decimal creditLimit,
            int paymentTermDays = 30,
            string dueDatePolicy = "FromInvoiceDate",
            string primaryContactName = "",
            string primaryContactEmail = "",
            string primaryContactPhone = "",
            int? propertyId = null)
        {
            var targetPropertyId = propertyId ?? 1;
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableCorporateAccounts, targetPropertyId))
                throw new InvalidOperationException("Corporate accounts module is currently disabled by property configuration.");

            var account = new CorporateAccount
            {
                PropertyId = targetPropertyId,
                CompanyName = companyName,
                RegistrationOrTaxId = registrationOrTaxId,
                BillingAddress = billingAddress,
                CreditLimit = creditLimit,
                PaymentTermDays = paymentTermDays > 0 ? paymentTermDays : 30,
                DueDatePolicy = dueDatePolicy,
                CurrentOutstandingArBalance = 0m,
                AccountStatus = "Active",
                PrimaryContactName = primaryContactName,
                PrimaryContactEmail = primaryContactEmail,
                PrimaryContactPhone = primaryContactPhone,
                CreatedAt = DateTime.UtcNow
            };

            _db.CorporateAccounts.Add(account);
            await _db.SaveChangesAsync();

            _logger.LogInformation("Created corporate account {Company} with credit limit {Limit}",
                account.CompanyName, creditLimit);

            return account;
        }

        public async Task<CorporateAccount> UpdateCreditTermsAsync(
            int corporateAccountId,
            decimal newCreditLimit,
            int newPaymentTermDays,
            string newDueDatePolicy,
            string actor,
            string reason,
            int? propertyId = null)
        {
            var targetPropertyId = propertyId ?? 1;
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableCorporateAccounts, targetPropertyId))
                throw new InvalidOperationException("Corporate accounts module is currently disabled by property configuration.");

            var account = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                c.Id == corporateAccountId && c.PropertyId == targetPropertyId);
            if (account == null)
                throw new KeyNotFoundException($"Corporate account {corporateAccountId} not found.");

            var oldLimit = account.CreditLimit;
            account.CreditLimit = newCreditLimit;
            account.PaymentTermDays = newPaymentTermDays;
            account.DueDatePolicy = newDueDatePolicy;

            await _db.SaveChangesAsync();

            _logger.LogInformation("Updated credit terms for {Company} by {Actor}. Old limit: {OldLimit}, New limit: {NewLimit}. Reason: {Reason}",
                account.CompanyName, actor, oldLimit, newCreditLimit, reason);

            return account;
        }

        public async Task<CorporateContractedRate> AddContractedRateAsync(
            int corporateAccountId,
            string roomType,
            decimal contractedNightlyRate,
            DateTime startDate,
            DateTime endDate,
            string blackoutDatesSummary = "",
            int? propertyId = null)
        {
            var targetPropertyId = propertyId ?? 1;
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableCorporateAccounts, targetPropertyId))
                throw new InvalidOperationException("Corporate accounts module is currently disabled by property configuration.");

            var account = await _db.CorporateAccounts.FirstOrDefaultAsync(c =>
                c.Id == corporateAccountId && c.PropertyId == targetPropertyId);
            if (account == null)
                throw new KeyNotFoundException($"Corporate account {corporateAccountId} not found.");

            var rate = new CorporateContractedRate
            {
                PropertyId = targetPropertyId,
                CorporateAccountId = corporateAccountId,
                RoomType = roomType,
                ContractedNightlyRate = contractedNightlyRate,
                StartDate = startDate,
                EndDate = endDate,
                BlackoutDatesSummary = blackoutDatesSummary,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _db.CorporateContractedRates.Add(rate);
            await _db.SaveChangesAsync();

            return rate;
        }

        public async Task<decimal?> GetContractedRateAsync(int corporateAccountId, string roomType, DateTime stayDate, int? propertyId = null)
        {
            var rate = await _db.CorporateContractedRates
                .Where(r => r.CorporateAccountId == corporateAccountId &&
                            (!propertyId.HasValue || r.PropertyId == propertyId.Value) &&
                            r.RoomType == roomType &&
                            r.IsActive &&
                            r.StartDate <= stayDate &&
                            r.EndDate >= stayDate)
                .OrderByDescending(r => r.CreatedAt)
                .FirstOrDefaultAsync();

            return rate?.ContractedNightlyRate;
        }

        public async Task<List<CorporateAccount>> GetAllAccountsAsync(int? propertyId = null)
        {
            var query = _db.CorporateAccounts.AsQueryable();
            if (propertyId.HasValue)
            {
                query = query.Where(c => c.PropertyId == propertyId.Value);
            }

            return await query
                .OrderBy(c => c.CompanyName)
                .ToListAsync();
        }

        public async Task<CorporateAccount?> GetAccountByIdAsync(int corporateAccountId, int? propertyId = null)
        {
            return await _db.CorporateAccounts
                .FirstOrDefaultAsync(c => c.Id == corporateAccountId &&
                    (!propertyId.HasValue || c.PropertyId == propertyId.Value));
        }
    }
}
