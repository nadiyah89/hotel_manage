using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Billing;

public static class InvoicePropertyScope
{
    public static int Require(int invoiceStayId, int? actualStayId, int? propertyId, int? folioStayId)
    {
        if (invoiceStayId <= 0 || actualStayId != invoiceStayId || folioStayId != invoiceStayId || propertyId is not > 0)
            throw new InvalidOperationException("Invoice property ownership could not be verified.");
        return propertyId.Value;
    }
}

/// <summary>
/// Authoritative domain service for generating and managing immutable guest tax invoices.
/// Invoices are constructed from finalized folio data without independent recalculation.
/// </summary>
public class InvoiceService(
    ApplicationDbContext db,
    HotelAuditService auditService,
    ILogger<InvoiceService> logger,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null)
{
    public async Task<InvoiceViewModel?> GetIssuedInvoiceForFolioAsync(int folioId)
    {
        var invoice = await db.Invoices.AsNoTracking().Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.FolioId == folioId);
        return invoice == null ? null : await MapToViewModelAsync(invoice);
    }

    /// <summary>
    /// Generates or retrieves an existing invoice for a guest folio.
    /// Idempotent: If an invoice was already issued for this folio, returns the existing invoice.
    /// </summary>
    public async Task<InvoiceViewModel> GenerateInvoiceForFolioAsync(
        int folioId,
        string actor,
        string? guestGstin = null,
        string? billingAddress = null)
    {
        // Check if invoice already exists for this folio
        var existingInvoice = await db.Invoices
            .Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.FolioId == folioId);

        if (existingInvoice != null)
        {
            logger.LogInformation("[SharannOS Invoice] Invoice {InvoiceNo} already exists for Folio {FolioId}. Returning existing.",
                existingInvoice.InvoiceNumber, folioId);
            return await MapToViewModelAsync(existingInvoice);
        }

        // Load folio with all non-voided items and payments
        var folio = await db.Folios
            .Include(f => f.Items)
            .Include(f => f.Payments)
            .FirstOrDefaultAsync(f => f.Id == folioId);

        if (folio == null)
            throw new InvalidOperationException($"Folio with ID {folioId} not found.");

        var stay = await db.CheckIns.FindAsync(folio.CheckInId);
        if (stay == null)
            throw new InvalidOperationException($"Stay with ID {folio.CheckInId} not found.");

        const int maxRetries = 5;
        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            // Concurrency check inside loop: did another thread create it while we waited?
            var concurrentInvoice = await db.Invoices
                .Include(i => i.Items)
                .FirstOrDefaultAsync(i => i.FolioId == folioId);

            if (concurrentInvoice != null)
            {
                logger.LogInformation("[SharannOS Invoice] Concurrent thread created invoice {InvoiceNo} for Folio {FolioId}.",
                    concurrentInvoice.InvoiceNumber, folioId);
                return await MapToViewModelAsync(concurrentInvoice);
            }

            // Generate next deterministic sequential invoice number
            var invoiceNumber = await GenerateNextInvoiceNumberAsync(stay.PropertyId);

            var invoice = new Invoice
            {
                InvoiceNumber = invoiceNumber,
                FolioId = folio.Id,
                CheckInId = folio.CheckInId,
                GuestName = folio.GuestName,
                GuestTaxId = guestGstin?.Trim() ?? string.Empty,
                BillingAddress = billingAddress?.Trim() ?? string.Empty,
                StayArrivalDate = stay.CheckInDate,
                StayDepartureDate = stay.CheckOutDate,
                RoomName = folio.RoomName,
                SubTotal = folio.SubTotal,
                TaxAmount = folio.TaxTotal,
                DiscountAmount = folio.DiscountTotal,
                GrandTotal = folio.GrandTotal,
                PaidAmount = folio.TotalPaid,
                BalanceDue = folio.OutstandingBalance,
                Status = folio.IsSettled ? "Paid" : "Issued",
                IssuedAt = DateTime.UtcNow,
                IssuedBy = string.IsNullOrWhiteSpace(actor) ? "Staff" : actor
            };

            // Snapshot all active (non-voided) line items into immutable invoice items
            foreach (var item in folio.Items.Where(i => !i.IsVoided))
            {
                invoice.Items.Add(new InvoiceItem
                {
                    Type = item.Type,
                    Description = item.Description,
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice,
                    TaxAmount = item.TaxAmount,
                    DiscountAmount = item.DiscountAmount,
                    NetAmount = item.NetAmount
                });
            }

            try
            {
                db.Invoices.Add(invoice);
                await db.SaveChangesAsync();

                await auditService.LogAsync(
                    nameof(Invoice),
                    invoice.Id.ToString(),
                    HotelAuditActions.InvoiceGenerated,
                    actor,
                    new { InvoiceNumber = invoiceNumber, FolioId = folioId, GrandTotal = invoice.GrandTotal });

                // Central Automation Engine event publishing (Isolated from invoice issuance outcome)
                if (automationEngine != null)
                {
                    try
                    {
                        await automationEngine.PublishAsync(
                            Dotnetdashboard.Domain.Automation.AutomationEventTypes.InvoiceIssued,
                            nameof(Invoice),
                            invoice.Id.ToString(),
                            new
                            {
                                GuestName = invoice.GuestName,
                                Email = stay.Email,
                                MobileNo = stay.MobileNo,
                                RoomNumber = invoice.RoomName,
                                InvoiceNumber = invoice.InvoiceNumber,
                                InvoiceAmount = $"₹{invoice.GrandTotal:N2}",
                                CheckInDate = invoice.StayArrivalDate.ToString("dd MMM yyyy"),
                                CheckOutDate = invoice.StayDepartureDate.ToString("dd MMM yyyy")
                            },
                            stay.PropertyId,
                            actor);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to publish InvoiceIssued event for Invoice {InvoiceNumber} (isolated)", invoice.InvoiceNumber);
                    }
                }

                return await MapToViewModelAsync(invoice, folio.Payments);
            }
            catch (DbUpdateException ex)
            {
                logger.LogWarning(ex, "[SharannOS Invoice] Concurrency race detected on invoice generation (attempt {Attempt}/{MaxRetries}) for Folio {FolioId}. Retrying...",
                    attempt, maxRetries, folioId);

                // Detach failed entities so EF tracking state is clean for retry
                db.Entry(invoice).State = EntityState.Detached;
                foreach (var item in invoice.Items)
                {
                    db.Entry(item).State = EntityState.Detached;
                }

                if (attempt == maxRetries)
                    throw;

                await Task.Delay(30 * attempt);
            }
        }

        throw new InvalidOperationException($"Failed to generate unique invoice for Folio {folioId} after {maxRetries} attempts.");
    }

    /// <summary>
    /// Generates next sequential unique invoice number in format {PREFIX}-YYYY-XXXXX.
    /// Safely computes the next sequence from the maximum existing number for the calendar year and property.
    /// </summary>
    private async Task<string> GenerateNextInvoiceNumberAsync(int propertyId = 1)
    {
        var company = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        var customPrefix = !string.IsNullOrWhiteSpace(company?.InvoicePrefix) ? company.InvoicePrefix.Trim().ToUpperInvariant() : "INV";
        var year = DateTime.UtcNow.Year;
        var prefix = $"{customPrefix}-{year}-";

        var latestInvoiceNumber = await db.Invoices
            .Where(i => i.InvoiceNumber.StartsWith(prefix))
            .OrderByDescending(i => i.InvoiceNumber)
            .Select(i => i.InvoiceNumber)
            .FirstOrDefaultAsync();

        int nextSequence = 1;
        if (!string.IsNullOrEmpty(latestInvoiceNumber) && latestInvoiceNumber.Length > prefix.Length)
        {
            var suffix = latestInvoiceNumber.Substring(prefix.Length);
            if (int.TryParse(suffix, out var parsed))
            {
                nextSequence = parsed + 1;
            }
            else
            {
                var count = await db.Invoices.CountAsync(i => i.InvoiceNumber.StartsWith(prefix));
                nextSequence = count + 1;
            }
        }

        return $"{prefix}{nextSequence:D5}";
    }

    /// <summary>
    /// Maps domain Invoice entity to InvoiceViewModel with company profile details.
    /// </summary>
    private async Task<InvoiceViewModel> MapToViewModelAsync(Invoice invoice, List<StayPayment>? payments = null)
    {
        var stay = invoice.CheckInId > 0 ? await db.CheckIns.FindAsync(invoice.CheckInId) : null;
        var folioStayId = await db.Folios.AsNoTracking().Where(f => f.Id == invoice.FolioId)
            .Select(f => (int?)f.CheckInId).SingleOrDefaultAsync();
        var propId = InvoicePropertyScope.Require(invoice.CheckInId, stay?.Id, stay?.PropertyId, folioStayId);
        var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == propId);

        if (payments == null)
        {
            payments = await db.StayPayments
                .Where(p => p.CheckInId == invoice.CheckInId && p.Status != PaymentStatus.Voided)
                .ToListAsync();
        }

        return new InvoiceViewModel
        {
            InvoiceId = invoice.Id,
            InvoiceNumber = invoice.InvoiceNumber,
            FolioId = invoice.FolioId,
            CheckInId = invoice.CheckInId,
            HotelName = company?.HotelName ?? string.Empty,
            HotelAddress = company?.Address ?? "",
            HotelGstin = company?.GstNo ?? "",
            HotelPhone = company?.ContactNo ?? "",
            HotelEmail = company?.Email ?? "",
            GuestName = invoice.GuestName,
            GuestTaxId = invoice.GuestTaxId,
            BillingAddress = invoice.BillingAddress,
            RoomName = invoice.RoomName,
            StayArrivalDate = invoice.StayArrivalDate,
            StayDepartureDate = invoice.StayDepartureDate,
            SubTotal = invoice.SubTotal,
            TaxAmount = invoice.TaxAmount,
            DiscountAmount = invoice.DiscountAmount,
            GrandTotal = invoice.GrandTotal,
            PaidAmount = invoice.PaidAmount,
            BalanceDue = invoice.BalanceDue,
            Status = invoice.Status,
            IssuedAt = invoice.IssuedAt,
            IssuedBy = invoice.IssuedBy,
            Items = invoice.Items.Select(i => new InvoiceItemViewModel
            {
                Id = i.Id,
                Type = i.Type,
                Description = i.Description,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                TaxAmount = i.TaxAmount,
                DiscountAmount = i.DiscountAmount,
                NetAmount = i.NetAmount
            }).ToList(),
            Payments = payments.Select(p => new InvoicePaymentViewModel
            {
                Id = p.Id,
                Amount = p.Amount,
                Method = p.Method,
                Reference = p.Reference,
                Date = p.CreatedAt
            }).ToList()
        };
    }
}
