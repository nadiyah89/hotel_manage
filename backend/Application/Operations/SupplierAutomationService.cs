using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Operations;

public class SupplierAutomationService(
    ApplicationDbContext db,
    OperationalAttentionService attentionService,
    ILogger<SupplierAutomationService>? logger = null)
{
    public async Task<string?> RecordSupplierPaymentAsync(int purchaseId, string actor = "Finance")
    {
        var purchase = await db.Purchases.FindAsync(purchaseId);
        if (purchase == null)
        {
            return "Supplier invoice not found.";
        }

        if (purchase.PaymentStatus == "Paid")
        {
            return null;
        }

        purchase.PaymentStatus = "Paid";
        purchase.PaidAt = DateTime.UtcNow;
        purchase.PaidBy = actor;

        await attentionService.ResolveAsync($"SupplierDue:{nameof(Purchase)}:{purchase.Id}");
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Supplier A/P] Purchase {PurchaseId} marked paid by {Actor}.", purchaseId, actor);
        return null;
    }
}
