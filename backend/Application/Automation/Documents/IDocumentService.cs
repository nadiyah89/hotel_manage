using Dotnetdashboard.Domain.Automation;

namespace Dotnetdashboard.Application.Automation.Documents;

public interface IDocumentService
{
    Task<DocumentArtifact> GenerateBookingConfirmationAsync(int bookingId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateTaxInvoiceAsync(int invoiceId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GeneratePaymentReceiptAsync(int paymentId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateFolioStatementAsync(int stayId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateSupplierProcurementRecordAsync(int purchaseId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateFoodOrderReceiptAsync(int orderId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateLaundryBillAsync(int laundryOrderId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateTransportBillAsync(int transportBookingId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateRegistrationSummaryAsync(int stayId, string actor = "AutomationEngine", int? authorizedPropertyId = null);
    Task<DocumentArtifact> GenerateNightAuditSummaryAsync(int snapshotId, string actor = "AutomationEngine", int? authorizedPropertyId = null);

    Task<DocumentArtifact?> GetBySecureTokenAsync(string token);
    Task<DocumentArtifact?> GetByIdAsync(int id, int? authorizedPropertyId = null);
    Task<List<DocumentArtifact>> SearchDocumentsAsync(string? query, string? documentType, int? stayId, int page = 1, int pageSize = 25, int? propertyId = null);
}
