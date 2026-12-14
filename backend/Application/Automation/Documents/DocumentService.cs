using System.Text;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.Documents;

public class DocumentService : IDocumentService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<DocumentService> _logger;

    public DocumentService(
        ApplicationDbContext db,
        ILogger<DocumentService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<DocumentArtifact> GenerateBookingConfirmationAsync(int bookingId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var booking = await _db.GuestBookings
            .Include(b => b.EnhancementSnapshots)
            .FirstOrDefaultAsync(b => b.Id == bookingId)
            ?? throw new InvalidOperationException($"Booking #{bookingId} not found.");

        if (authorizedPropertyId.HasValue && booking.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Booking #{bookingId} belongs to Property #{booking.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.BookingConfirmation && d.EntityName == nameof(GuestBooking) &&
            d.EntityId == bookingId.ToString() && d.PropertyId == booking.PropertyId && !d.IsVoided);

        if (existing != null) return existing;

        var property = await _db.HotelProperties.FindAsync(booking.PropertyId);
        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == booking.PropertyId);
        var propertyName = company?.HotelName ?? property?.Name ?? "Sharann Luxury Palace & Resorts";
        var propertyCity = company?.City ?? "India";

        var docNum = $"BK-{booking.Id:D5}";
        var fileName = $"Sharann-Booking-{docNum}.html";
        var nights = Math.Max(1, (booking.CheckOutDate.Date - booking.CheckInDate.Date).Days);

        var enhancementsHtml = new StringBuilder();
        if (booking.EnhancementSnapshots != null && booking.EnhancementSnapshots.Count > 0)
        {
            var requestedIncludedInAcceptedTotal = booking.EnhancementsTotal >
                booking.EnhancementSnapshots.Where(enh => enh.IsGuaranteed).Sum(enh => enh.GrandTotal);
            enhancementsHtml.Append("""
            <div style="margin-top: 20px;">
                <strong style="color: #201712; font-size: 14px;">Selected Enhancements & Tailored Experiences:</strong>
                <table class="doc-table" style="margin-top: 8px;">
                    <thead>
                        <tr>
                            <th>Enhancement</th>
                            <th>Commitment</th>
                            <th>Quantity</th>
                            <th style="text-align: right;">Total Amount</th>
                        </tr>
                    </thead>
                    <tbody>
            """);

            foreach (var enh in booking.EnhancementSnapshots)
            {
                enhancementsHtml.Append($"""
                    <tr>
                        <td><strong>{enh.DisplayName}</strong><br><small style="color: #665c52;">{enh.Category}</small></td>
                        <td><span style="font-size: 11px; padding: 2px 6px; border-radius: 4px; background: {(enh.IsGuaranteed ? "#dcfce7; color: #15803d;" : "#fef9c3; color: #854d0e;")} font-weight: bold;">{(enh.IsGuaranteed ? "CONFIRMED" : "REQUESTED")}</span></td>
                        <td>{enh.Quantity}</td>
                        <td style="text-align: right; font-weight: bold;">{(enh.IsGuaranteed ? $"₹{enh.GrandTotal:N0}" : requestedIncludedInAcceptedTotal ? $"₹{enh.GrandTotal:N0} (accepted total)" : $"Estimate ₹{enh.GrandTotal:N0} (not charged)")}</td>
                    </tr>
                """);
            }

            enhancementsHtml.Append("""
                    </tbody>
                </table>
            </div>
            """);
        }

        var totalsHtml = $"""
        <table class="totals-table">
            <tr>
                <td>Room Tariff Subtotal:</td>
                <td>₹{booking.SubTotal:N2}</td>
            </tr>
            <tr>
                <td>Statutory GST & Taxes:</td>
                <td>₹{booking.TaxAmount:N2}</td>
            </tr>
            <tr class="grand-total-row">
                <td>Grand Total:</td>
                <td>₹{booking.GrandTotal:N2}</td>
            </tr>
        </table>
        <div style="font-size: 12px; color: #665c52; margin-top: 6px;">
            Payment Method: <strong>{booking.PaymentGuaranteeType}</strong> | Status: <strong>{booking.PaymentStatus}</strong>
        </div>
        """;

        var html = WrapSharannDocument(
            documentTypeTitle: "RESERVATION CONFIRMATION",
            documentNumber: docNum,
            documentDate: booking.CreatedAt.ToString("dd MMM yyyy"),
            statusBadge: booking.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Guest Details:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{booking.GuestName}</span><br>
                <span>Mobile: {booking.MobileNo}</span><br>
                <span>Email: {booking.Email}</span>
            </div>
            <div>
                <strong>Reservation Particulars:</strong><br>
                <span>Booking ID: #{booking.Id}</span><br>
                <span>Property: {propertyName}, {propertyCity}</span><br>
                <span>Board Plan: {(string.IsNullOrWhiteSpace(booking.BoardPlan) ? "European Plan (EP)" : booking.BoardPlan)}</span>
            </div>
            """,
            bodyHtml: $"""
            <table class="doc-table">
                <thead>
                    <tr>
                        <th>Accommodation Category</th>
                        <th>Check-In</th>
                        <th>Check-Out</th>
                        <th>Duration</th>
                        <th>Occupancy</th>
                    </tr>
                </thead>
                <tbody>
                    <tr>
                        <td style="font-weight: bold;">{(string.IsNullOrWhiteSpace(booking.RoomName) ? "Luxury Palace Suite" : booking.RoomName)}</td>
                        <td>{booking.CheckInDate:dd MMM yyyy} (From {company?.CheckInTime ?? "14:00"})</td>
                        <td>{booking.CheckOutDate:dd MMM yyyy} (Until {company?.CheckOutTime ?? "11:00"})</td>
                        <td>{nights} Night(s)</td>
                        <td>{booking.Adults} Adult(s), {booking.Children} Child(ren)</td>
                    </tr>
                </tbody>
            </table>

            {enhancementsHtml}

            {(string.IsNullOrWhiteSpace(booking.SpecialRequest) && string.IsNullOrWhiteSpace(booking.GuestPreferences) ? "" : $"""
            <div style="margin-top: 20px; padding: 14px; background: #faf7f2; border-left: 3px solid #b8863b; font-size: 13px;">
                <strong>Guest Preferences &amp; Requests:</strong><br>
                {booking.GuestPreferences}<br>
                {booking.SpecialRequest}
            </div>
            """)}

            <div style="margin-top: 24px; font-size: 13px; color: #665c52; line-height: 1.6;">
                <strong>Arrival &amp; Concierge Notes:</strong><br>
                Early check-in and late check-out are subject to availability. Contact the hotel for arrival assistance.
            </div>
            """,
            totalsHtml: totalsHtml,
            footerIdentity: System.Net.WebUtility.HtmlEncode(propertyName)
        );

        var doc = new DocumentArtifact
        {
            PropertyId = booking.PropertyId,
            DocumentType = DocumentTypes.BookingConfirmation,
            DocumentNumber = docNum,
            EntityName = nameof(GuestBooking),
            EntityId = booking.Id.ToString(),
            Title = $"Booking Confirmation · {booking.GuestName} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateTaxInvoiceAsync(int invoiceId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var invoice = await _db.Invoices
            .Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.Id == invoiceId)
            ?? throw new InvalidOperationException($"Invoice #{invoiceId} not found.");

        var stay = await _db.CheckIns.FindAsync(invoice.CheckInId);
        var docPropertyId = stay?.PropertyId ?? 1;

        if (authorizedPropertyId.HasValue && docPropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Invoice #{invoiceId} belongs to Property #{docPropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.TaxInvoice && d.EntityId == invoice.Id.ToString());

        if (existing != null) return existing;

        var docNum = invoice.InvoiceNumber;
        var fileName = $"Sharann-Invoice-{docNum}.html";

        var itemsRows = new StringBuilder();
        int idx = 1;
        foreach (var item in invoice.Items)
        {
            itemsRows.Append($"""
            <tr>
                <td style="text-align: center;">{idx++}</td>
                <td style="font-weight: 600;">{item.Description}</td>
                <td style="text-align: center;">{item.Type}</td>
                <td style="text-align: right;">{item.Quantity}</td>
                <td style="text-align: right;">₹{item.UnitPrice:N2}</td>
                <td style="text-align: right;">₹{item.TaxAmount:N2}</td>
                <td style="text-align: right; font-weight: bold;">₹{(item.NetAmount + item.TaxAmount):N2}</td>
            </tr>
            """);
        }

        var html = WrapSharannDocument(
            documentTypeTitle: "TAX INVOICE",
            documentNumber: docNum,
            documentDate: invoice.IssuedAt.ToString("dd MMM yyyy"),
            statusBadge: invoice.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Billed To:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{invoice.GuestName}</span><br>
                {(string.IsNullOrWhiteSpace(invoice.BillingAddress) ? "" : $"<span>{invoice.BillingAddress}</span><br>")}
                {(string.IsNullOrWhiteSpace(invoice.GuestTaxId) ? "" : $"<span>GSTIN / PAN: {invoice.GuestTaxId}</span><br>")}
                <span>Room: {invoice.RoomName}</span>
            </div>
            <div>
                <strong>Stay Particulars:</strong><br>
                <span>Invoice No: {invoice.InvoiceNumber}</span><br>
                <span>Arrival: {invoice.StayArrivalDate:dd MMM yyyy}</span><br>
                <span>Departure: {invoice.StayDepartureDate:dd MMM yyyy}</span><br>
                <span>Issued By: {invoice.IssuedBy}</span>
            </div>
            """,
            bodyHtml: $"""
            <table class="doc-table">
                <thead>
                    <tr>
                        <th style="width: 40px; text-align: center;">#</th>
                        <th>Particulars / Description</th>
                        <th style="text-align: center;">SAC / HSN</th>
                        <th style="text-align: right;">Qty</th>
                        <th style="text-align: right;">Rate</th>
                        <th style="text-align: right;">GST Tax</th>
                        <th style="text-align: right;">Total (INR)</th>
                    </tr>
                </thead>
                <tbody>
                    {itemsRows}
                </tbody>
            </table>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Taxable Subtotal:</span>
                    <strong>₹{invoice.SubTotal:N2}</strong>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Applicable GST:</span>
                    <strong>₹{invoice.TaxAmount:N2}</strong>
                </div>
                {(invoice.DiscountAmount > 0 ? $"""
                <div style="display: flex; justify-content: space-between; padding: 4px 0; color: #7a1020;">
                    <span>Discount:</span>
                    <strong>-₹{invoice.DiscountAmount:N2}</strong>
                </div>
                """ : "")}
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; border-bottom: 2px solid #7a1020; font-size: 16px; margin-top: 6px;">
                    <span style="font-weight: bold; color: #7a1020;">Grand Total:</span>
                    <strong style="color: #7a1020;">₹{invoice.GrandTotal:N2}</strong>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 4px 0; margin-top: 6px;">
                    <span>Settled / Paid:</span>
                    <span style="color: #27ae60; font-weight: bold;">₹{invoice.PaidAmount:N2}</span>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Balance Due:</span>
                    <strong>₹{invoice.BalanceDue:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = docPropertyId,
            DocumentType = DocumentTypes.TaxInvoice,
            DocumentNumber = docNum,
            EntityName = nameof(Dotnetdashboard.Domain.Finance.Invoice),
            EntityId = invoice.Id.ToString(),
            CheckInId = invoice.CheckInId,
            Title = $"Tax Invoice · {invoice.GuestName} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GeneratePaymentReceiptAsync(int paymentId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var payment = await _db.StayPayments.FindAsync(paymentId)
            ?? throw new InvalidOperationException($"Payment #{paymentId} not found.");

        var stay = await _db.CheckIns.FindAsync(payment.CheckInId);
        var docPropertyId = stay?.PropertyId ?? 1;

        if (authorizedPropertyId.HasValue && docPropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Payment #{paymentId} belongs to Property #{docPropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.PaymentReceipt && d.EntityId == paymentId.ToString());

        if (existing != null) return existing;

        var docNum = $"RCP-{payment.Id:D6}";
        var fileName = $"Sharann-Receipt-{docNum}.html";

        var html = WrapSharannDocument(
            documentTypeTitle: "OFFICIAL PAYMENT RECEIPT",
            documentNumber: docNum,
            documentDate: (payment.SettledAt ?? payment.CreatedAt).ToString("dd MMM yyyy HH:mm"),
            statusBadge: payment.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Received From:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{(stay?.GuestName ?? "Guest")}</span><br>
                <span>Mobile: {stay?.MobileNo}</span><br>
                <span>Email: {stay?.Email}</span>
            </div>
            <div>
                <strong>Receipt Metadata:</strong><br>
                <span>Receipt Number: {docNum}</span><br>
                <span>Tender Instrument: {payment.Method}</span><br>
                <span>Reference / UTR: {(string.IsNullOrWhiteSpace(payment.Reference) ? "N/A" : payment.Reference)}</span><br>
                <span>Recorded By: {payment.RecordedBy}</span>
            </div>
            """,
            bodyHtml: $"""
            <div style="background: #fdfaf6; border: 1px solid #ebdcc8; padding: 24px; border-radius: 6px; text-align: center; margin: 20px 0;">
                <span style="font-size: 13px; text-transform: uppercase; letter-spacing: 1px; color: #8c7d6e;">Total Amount Received</span>
                <div style="font-size: 36px; font-weight: bold; color: #7a1020; margin: 8px 0; font-family: 'Georgia', serif;">₹{payment.Amount:N2}</div>
                <div style="font-size: 13px; color: #4a3e35;">Payment status: <strong>{payment.Status}</strong> &bull; Stay Account #{payment.CheckInId}</div>
            </div>

            {(string.IsNullOrWhiteSpace(payment.Notes) ? "" : $"""
            <div style="font-size: 13px; color: #665c52; margin-top: 14px;">
                <strong>Payment Notes / Remarks:</strong> {payment.Notes}
            </div>
            """)}
            """,
            totalsHtml: ""
        );

        var doc = new DocumentArtifact
        {
            PropertyId = docPropertyId,
            DocumentType = DocumentTypes.PaymentReceipt,
            DocumentNumber = docNum,
            EntityName = nameof(StayPayment),
            EntityId = payment.Id.ToString(),
            CheckInId = payment.CheckInId,
            Title = $"Payment Receipt · ₹{payment.Amount:N2} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateFolioStatementAsync(int stayId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var stay = await _db.CheckIns.FindAsync(stayId)
            ?? throw new InvalidOperationException($"Stay #{stayId} not found.");

        var docPropertyId = stay.PropertyId;

        if (authorizedPropertyId.HasValue && docPropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Stay #{stayId} belongs to Property #{docPropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var folio = await new BillingService(_db).FolioAsync(stayId)
            ?? throw new InvalidOperationException($"Stay #{stayId} folio not found.");

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.FolioStatement && d.EntityId == stayId.ToString());

        if (existing != null) return existing;

        var docNum = $"FOL-{stayId:D5}";
        var fileName = $"Sharann-Folio-{docNum}.html";

        var paymentsRows = new StringBuilder();
        foreach (var p in folio.Payments)
        {
            paymentsRows.Append($"""
            <tr>
                <td>{p.CreatedAt:dd MMM yyyy HH:mm}</td>
                <td>Payment ({p.Method}) — Ref: {p.Reference}</td>
                <td style="text-align: right; color: #27ae60; font-weight: bold;">₹{p.Amount:N2}</td>
                <td style="text-align: center;">{p.Status}</td>
            </tr>
            """);
        }

        var html = WrapSharannDocument(
            documentTypeTitle: "GUEST FOLIO LEDGER STATEMENT",
            documentNumber: docNum,
            documentDate: DateTime.UtcNow.ToString("dd MMM yyyy HH:mm"),
            statusBadge: folio.IsSettled ? "Settled" : "Outstanding",
            headerDetailsHtml: $"""
            <div>
                <strong>Guest Account:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{folio.GuestName}</span><br>
                <span>Mobile: {folio.MobileNo}</span><br>
                <span>Email: {folio.Email}</span><br>
                <span>Room: {folio.RoomName}</span>
            </div>
            <div>
                <strong>Stay Profile:</strong><br>
                <span>Stay ID: #{folio.CheckInId}</span><br>
                <span>Arrival: {folio.ArrivalDate:dd MMM yyyy}</span><br>
                <span>Departure: {folio.DepartureDate:dd MMM yyyy}</span><br>
                <span>Status: {(folio.IsCheckedOut ? $"Departed ({folio.CheckedOutAt:dd MMM HH:mm})" : "In-House")}</span>
            </div>
            """,
            bodyHtml: $"""
            <h4 style="color: #7a1020; font-family: 'Georgia', serif; margin-bottom: 8px;">Charges Summary</h4>
            <table class="doc-table">
                <thead>
                    <tr>
                        <th>Posting Category</th>
                        <th style="text-align: right;">Amount (INR)</th>
                    </tr>
                </thead>
                <tbody>
                    <tr><td>Room Charges</td><td style="text-align: right;">₹{folio.RoomCharge:N2}</td></tr>
                    <tr><td>Extra Guest Entitlements</td><td style="text-align: right;">₹{folio.ExtraGuestCharges:N2}</td></tr>
                    <tr><td>Food &amp; Dining Orders</td><td style="text-align: right;">₹{folio.FoodCharges:N2}</td></tr>
                    <tr><td>Additional Ancillary Postings</td><td style="text-align: right;">₹{folio.AdditionalCharges:N2}</td></tr>
                </tbody>
            </table>

            <h4 style="color: #7a1020; font-family: 'Georgia', serif; margin: 20px 0 8px 0;">Credits &amp; Settlement Payments</h4>
            <table class="doc-table">
                <thead>
                    <tr>
                        <th>Date &amp; Time</th>
                        <th>Instrument / Description</th>
                        <th style="text-align: right;">Credit Paid</th>
                        <th style="text-align: center;">Status</th>
                    </tr>
                </thead>
                <tbody>
                    {paymentsRows}
                </tbody>
            </table>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Total Posted Charges:</span>
                    <strong>₹{folio.GrandTotal:N2}</strong>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Total Credits &amp; Payments:</span>
                    <strong style="color: #27ae60;">₹{folio.TotalPaid:N2}</strong>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px; margin-top: 6px;">
                    <span style="font-weight: bold; color: #7a1020;">Net Balance Due:</span>
                    <strong style="color: {(folio.OutstandingBalance > 0 ? "#c0392b" : "#27ae60")};">₹{folio.OutstandingBalance:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = docPropertyId,
            DocumentType = DocumentTypes.FolioStatement,
            DocumentNumber = docNum,
            EntityName = nameof(CheckIn),
            EntityId = stayId.ToString(),
            CheckInId = stayId,
            Title = $"Folio Statement · {folio.GuestName} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateSupplierProcurementRecordAsync(int purchaseId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.Id == purchaseId)
            ?? throw new InvalidOperationException($"Supplier purchase record #{purchaseId} not found.");

        if (authorizedPropertyId.HasValue && purchase.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Purchase #{purchaseId} belongs to Property #{purchase.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.SupplierProcurementRecord && d.EntityId == purchaseId.ToString());

        if (existing != null) return existing;

        var docNum = purchase.InvoiceNo;
        var fileName = $"Sharann-Procurement-{docNum}.html";

        var itemsRows = new StringBuilder();
        int idx = 1;
        foreach (var item in purchase.Items)
        {
            itemsRows.Append($"""
            <tr>
                <td style="text-align: center;">{idx++}</td>
                <td style="font-weight: 600;">{item.ItemName}</td>
                <td style="text-align: center;">{item.Quantity} {item.Unit}</td>
                <td style="text-align: right;">₹{item.Rate:N2}</td>
                <td style="text-align: right; font-weight: bold;">₹{item.Amount:N2}</td>
            </tr>
            """);
        }

        var html = WrapSharannDocument(
            documentTypeTitle: "SUPPLIER PROCUREMENT INVOICE RECORD",
            documentNumber: docNum,
            documentDate: purchase.InvoiceDate.ToString("dd MMM yyyy"),
            statusBadge: "Recorded",
            headerDetailsHtml: $"""
            <div>
                <strong>Vendor / Supplier:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{purchase.Supplier}</span><br>
                <span>Vendor Bill Ref: {(string.IsNullOrWhiteSpace(purchase.PurchaseInvoiceNo) ? "N/A" : purchase.PurchaseInvoiceNo)}</span><br>
                <span>Payment Terms: 30 Days Net</span>
            </div>
            <div>
                <strong>Procurement Record:</strong><br>
                <span>System Invoice #: {purchase.InvoiceNo}</span><br>
                <span>Invoice Date: {purchase.InvoiceDate:dd MMM yyyy}</span><br>
                <span>Department: Hotel Inventory &amp; A/P</span>
            </div>
            """,
            bodyHtml: $"""
            <table class="doc-table">
                <thead>
                    <tr>
                        <th style="width: 40px; text-align: center;">#</th>
                        <th>Item Description / Specification</th>
                        <th style="text-align: center;">Quantity</th>
                        <th style="text-align: right;">Unit Price</th>
                        <th style="text-align: right;">Total (INR)</th>
                    </tr>
                </thead>
                <tbody>
                    {itemsRows}
                </tbody>
            </table>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px;">
                    <span style="font-weight: bold; color: #7a1020;">Gross Payable Amount:</span>
                    <strong style="color: #7a1020;">₹{purchase.Total:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = purchase.PropertyId,
            DocumentType = DocumentTypes.SupplierProcurementRecord,
            DocumentNumber = docNum,
            EntityName = nameof(Purchase),
            EntityId = purchase.Id.ToString(),
            Title = $"Supplier Invoice · {purchase.Supplier} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateFoodOrderReceiptAsync(int orderId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var order = await _db.FoodOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId)
            ?? throw new InvalidOperationException($"Food order #{orderId} not found.");

        if (authorizedPropertyId.HasValue && order.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Food order #{orderId} belongs to Property #{order.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.FoodOrderReceipt && d.EntityId == orderId.ToString());

        if (existing != null) return existing;

        var docNum = $"ORD-{order.Id:D5}";
        var fileName = $"Sharann-Order-{docNum}.html";

        var itemsRows = new StringBuilder();
        int idx = 1;
        foreach (var item in order.Items)
        {
            itemsRows.Append($"""
            <tr>
                <td style="text-align: center;">{idx++}</td>
                <td style="font-weight: 600;">{item.ItemName}</td>
                <td style="text-align: center;">{item.Quantity}</td>
                <td style="text-align: right;">₹{item.Price:N2}</td>
                <td style="text-align: right; font-weight: bold;">₹{(item.Price * item.Quantity):N2}</td>
            </tr>
            """);
        }

        var html = WrapSharannDocument(
            documentTypeTitle: "IN-ROOM DINING ORDER RECEIPT",
            documentNumber: docNum,
            documentDate: order.CreatedAt.ToString("dd MMM yyyy HH:mm"),
            statusBadge: order.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Guest &amp; Service Location:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">Room #{order.RoomId}</span><br>
                <span>Service: In-Room Dining Atelier</span>
            </div>
            <div>
                <strong>Order Particulars:</strong><br>
                <span>Order Reference: {docNum}</span><br>
                <span>Payment Status: {order.PaymentStatus}</span><br>
                <span>Kitchen Station: Maharaja Pavilion</span>
            </div>
            """,
            bodyHtml: $"""
            <table class="doc-table">
                <thead>
                    <tr>
                        <th style="width: 40px; text-align: center;">#</th>
                        <th>Culinary Item</th>
                        <th style="text-align: center;">Qty</th>
                        <th style="text-align: right;">Unit Price</th>
                        <th style="text-align: right;">Line Total</th>
                    </tr>
                </thead>
                <tbody>
                    {itemsRows}
                </tbody>
            </table>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px;">
                    <span style="font-weight: bold; color: #7a1020;">Total Billed:</span>
                    <strong style="color: #7a1020;">₹{order.TotalAmount:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = order.PropertyId,
            DocumentType = DocumentTypes.FoodOrderReceipt,
            DocumentNumber = docNum,
            EntityName = nameof(FoodOrder),
            EntityId = order.Id.ToString(),
            Title = $"Dining Receipt · Room {order.RoomId} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateLaundryBillAsync(int laundryOrderId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var order = await _db.LaundryOrders.FindAsync(laundryOrderId)
            ?? throw new InvalidOperationException($"Laundry order #{laundryOrderId} not found.");

        int docPropertyId = 1;
        if (order.CheckInId.HasValue)
        {
            var stay = await _db.CheckIns.FindAsync(order.CheckInId.Value);
            if (stay != null) docPropertyId = stay.PropertyId;
        }
        else if (order.RoomId.HasValue)
        {
            var room = await _db.Room.FindAsync(order.RoomId.Value);
            if (room != null) docPropertyId = room.PropertyId;
        }

        if (authorizedPropertyId.HasValue && docPropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Laundry order #{laundryOrderId} belongs to Property #{docPropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.LaundryBill && d.EntityId == laundryOrderId.ToString());

        if (existing != null) return existing;

        var docNum = $"LND-{order.Id:D5}";
        var fileName = $"Sharann-Laundry-{docNum}.html";

        var html = WrapSharannDocument(
            documentTypeTitle: "LAUNDRY & DRY CLEANING BILL",
            documentNumber: docNum,
            documentDate: order.CreatedAt.ToString("dd MMM yyyy HH:mm"),
            statusBadge: order.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Service Particulars:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">Room #{order.RoomId}</span><br>
                <span>Service Tier: {order.ServiceType}</span>
            </div>
            <div>
                <strong>Bill Reference:</strong><br>
                <span>Record #: {docNum}</span><br>
                <span>Pieces Count: {order.ItemCount} Piece(s)</span>
            </div>
            """,
            bodyHtml: $"""
            <div style="padding: 16px; background: #faf7f2; border: 1px solid #ebdcc8; border-radius: 4px;">
                <strong>Service Details:</strong><br>
                <span>Total Pieces Cleaned &amp; Pressed: {order.ItemCount}</span><br>
                <span>Special Garment Notes: {(string.IsNullOrWhiteSpace(order.ItemDetails) ? "Standard Care" : order.ItemDetails)}</span>
            </div>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px;">
                    <span style="font-weight: bold; color: #7a1020;">Laundry Service Charge:</span>
                    <strong style="color: #7a1020;">₹{order.TotalAmount:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = docPropertyId,
            DocumentType = DocumentTypes.LaundryBill,
            DocumentNumber = docNum,
            EntityName = nameof(LaundryOrder),
            EntityId = order.Id.ToString(),
            CheckInId = order.CheckInId,
            Title = $"Laundry Bill · Room {order.RoomId} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateTransportBillAsync(int transportBookingId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var booking = await _db.TransportBookings.FindAsync(transportBookingId)
            ?? throw new InvalidOperationException($"Transport booking #{transportBookingId} not found.");

        int docPropertyId = 1;
        if (booking.CheckInId.HasValue)
        {
            var stay = await _db.CheckIns.FindAsync(booking.CheckInId.Value);
            if (stay != null) docPropertyId = stay.PropertyId;
        }
        else if (booking.RoomId.HasValue)
        {
            var room = await _db.Room.FindAsync(booking.RoomId.Value);
            if (room != null) docPropertyId = room.PropertyId;
        }

        if (authorizedPropertyId.HasValue && docPropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Transport booking #{transportBookingId} belongs to Property #{docPropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.TransportBill && d.EntityId == transportBookingId.ToString());

        if (existing != null) return existing;

        var docNum = $"TRP-{booking.Id:D5}";
        var fileName = $"Sharann-Transport-{docNum}.html";

        var html = WrapSharannDocument(
            documentTypeTitle: "CHAUFFEURED TRANSPORT VOUCHER",
            documentNumber: docNum,
            documentDate: booking.CreatedAt.ToString("dd MMM yyyy"),
            statusBadge: booking.Status,
            headerDetailsHtml: $"""
            <div>
                <strong>Guest &amp; Routing:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{booking.GuestName}</span><br>
                <span>Pickup: {booking.PickupLocation}</span><br>
                <span>Drop-off: {booking.DropLocation}</span>
            </div>
            <div>
                <strong>Chauffeured Details:</strong><br>
                <span>Scheduled Time: {booking.ScheduledDateTime:dd MMM yyyy HH:mm}</span><br>
                <span>Vehicle: {(string.IsNullOrWhiteSpace(booking.VehicleNumber) ? booking.VehicleType : $"{booking.VehicleType} · {booking.VehicleNumber}")}</span><br>
                <span>Chauffeur: {(string.IsNullOrWhiteSpace(booking.DriverName) ? "Concierge Assigned" : booking.DriverName)}</span>
            </div>
            """,
            bodyHtml: $"""
            <div style="padding: 16px; background: #faf7f2; border: 1px solid #ebdcc8; border-radius: 4px;">
                <strong>Fleet &amp; Service Particulars:</strong><br>
                <span>Passengers: {booking.PassengerCount} &bull; Contact: {booking.ContactNumber}</span><br>
                <span>Route: {booking.PickupLocation} &rarr; {booking.DropLocation}</span>
            </div>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px;">
                    <span style="font-weight: bold; color: #7a1020;">Transport Fare:</span>
                    <strong style="color: #7a1020;">₹{booking.EstimatedAmount:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = docPropertyId,
            DocumentType = DocumentTypes.TransportBill,
            DocumentNumber = docNum,
            EntityName = nameof(TransportBooking),
            EntityId = booking.Id.ToString(),
            CheckInId = booking.CheckInId,
            Title = $"Transport Voucher · {booking.GuestName} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateRegistrationSummaryAsync(int stayId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var stay = await _db.CheckIns.FindAsync(stayId)
            ?? throw new InvalidOperationException($"Stay #{stayId} not found.");

        if (authorizedPropertyId.HasValue && stay.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Stay #{stayId} belongs to Property #{stay.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var room = await _db.Room.FindAsync(stay.RoomId);
        var roomName = room?.Name ?? $"Room {stay.RoomId}";

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.RegistrationSummary && d.EntityId == stayId.ToString());

        if (existing != null) return existing;

        var docNum = $"REG-{stayId:D5}";
        var fileName = $"Sharann-Registration-{docNum}.html";

        var html = WrapSharannDocument(
            documentTypeTitle: "GUEST REGISTRATION RECORD",
            documentNumber: docNum,
            documentDate: stay.CheckInDate.ToString("dd MMM yyyy HH:mm"),
            statusBadge: "Checked In",
            headerDetailsHtml: $"""
            <div>
                <strong>Guest Details:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">{stay.GuestName}</span><br>
                <span>Mobile: {stay.MobileNo}</span><br>
                <span>Email: {stay.Email}</span><br>
                <span>ID Proof: {stay.IdentityProof}</span>
            </div>
            <div>
                <strong>Stay Particulars:</strong><br>
                <span>Registration No: {docNum}</span><br>
                <span>Room Assigned: {roomName}</span><br>
                <span>Arrival: {stay.CheckInDate:dd MMM yyyy HH:mm}</span><br>
                <span>Expected Departure: {stay.CheckOutDate:dd MMM yyyy}</span><br>
                <span>Adults: {stay.Adults} &bull; Children: {stay.Children}</span>
            </div>
            """,
            bodyHtml: $"""
            <div style="background: #fdfaf6; border: 1px solid #ebdcc8; padding: 20px; border-radius: 6px; margin: 16px 0;">
                <h4 style="color: #7a1020; font-family: 'Georgia', serif; margin-top: 0; margin-bottom: 8px;">Registration Terms &amp; Conditions</h4>
                <p style="font-size: 12px; color: #5a4f47; margin: 0; line-height: 1.6;">
                    The guest agrees to abide by the resort guidelines and rules of occupancy. 
                    Checkout time is strictly 11:00 AM. Key cards must be returned upon departure.
                    Valid government identification has been presented and verified for all staying adult occupants.
                </p>
            </div>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Total Amount:</span>
                    <strong>₹{stay.TotalAmount:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = stay.PropertyId,
            DocumentType = DocumentTypes.RegistrationSummary,
            DocumentNumber = docNum,
            EntityName = nameof(CheckIn),
            EntityId = stayId.ToString(),
            CheckInId = stayId,
            Title = $"Registration Card · {stay.GuestName} · {docNum}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact> GenerateNightAuditSummaryAsync(int snapshotId, string actor = "AutomationEngine", int? authorizedPropertyId = null)
    {
        var snapshot = await _db.BusinessDateCloseSnapshots.FindAsync(snapshotId)
            ?? throw new InvalidOperationException($"Night audit close snapshot #{snapshotId} not found.");

        if (authorizedPropertyId.HasValue && snapshot.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Audit snapshot #{snapshotId} belongs to Property #{snapshot.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }

        var existing = await _db.DocumentArtifacts.FirstOrDefaultAsync(d =>
            d.DocumentType == DocumentTypes.NightAuditSummary && d.EntityId == snapshotId.ToString());

        if (existing != null) return existing;

        var docNum = $"NA-{snapshot.BusinessDate:yyyyMMdd}-{snapshot.PropertyId}";
        var fileName = $"Sharann-NightAudit-{docNum}.html";

        var html = WrapSharannDocument(
            documentTypeTitle: "NIGHT AUDIT CLOSE SUMMARY",
            documentNumber: docNum,
            documentDate: snapshot.ClosedAtUtc.ToString("dd MMM yyyy HH:mm"),
            statusBadge: snapshot.WasOverridden ? "Closed (Overridden)" : "Closed Clean",
            headerDetailsHtml: $"""
            <div>
                <strong>Audit Particulars:</strong><br>
                <span style="font-size: 16px; font-weight: bold; color: #201712;">Business Date: {snapshot.BusinessDate:dd MMM yyyy}</span><br>
                <span>Closed At: {snapshot.ClosedAtUtc:dd MMM yyyy HH:mm} UTC</span><br>
                <span>Closed By Staff: {snapshot.ClosedByStaff}</span><br>
                {(snapshot.WasOverridden ? $"<span style='color: #c0392b;'>Override Approver: {snapshot.OverrideApprover} ({snapshot.OverrideReason})</span><br>" : "")}
            </div>
            <div>
                <strong>Property Reference:</strong><br>
                <span>Property ID: #{snapshot.PropertyId}</span><br>
                <span>Audit Run ID: #{snapshot.Id}</span>
            </div>
            """,
            bodyHtml: $"""
            <table class="doc-table">
                <thead>
                    <tr>
                        <th>Revenue Center</th>
                        <th style="text-align: right;">Gross Billed (INR)</th>
                    </tr>
                </thead>
                <tbody>
                    <tr><td>Room Charges &amp; Accommodation</td><td style="text-align: right;">₹{snapshot.TotalRoomRevenue:N2}</td></tr>
                    <tr><td>Food &amp; Beverage / Dining</td><td style="text-align: right;">₹{snapshot.TotalFoodRevenue:N2}</td></tr>
                    <tr><td>Spa &amp; Wellness Atelier</td><td style="text-align: right;">₹{snapshot.TotalSpaRevenue:N2}</td></tr>
                    <tr><td>Ancillary / Other Services</td><td style="text-align: right;">₹{snapshot.TotalOtherRevenue:N2}</td></tr>
                    <tr><td>Taxes &amp; Statutory Levies</td><td style="text-align: right;">₹{snapshot.TotalTaxes:N2}</td></tr>
                </tbody>
            </table>

            <h4 style="color: #7a1020; font-family: 'Georgia', serif; margin: 20px 0 8px 0;">Settlements &amp; Collections</h4>
            <table class="doc-table">
                <thead>
                    <tr>
                        <th>Instrument</th>
                        <th style="text-align: right;">Collected (INR)</th>
                    </tr>
                </thead>
                <tbody>
                    <tr><td>Cash</td><td style="text-align: right;">₹{snapshot.CashCollected:N2}</td></tr>
                    <tr><td>Payment Cards</td><td style="text-align: right;">₹{snapshot.CardCollected:N2}</td></tr>
                    <tr><td>UPI / Digital</td><td style="text-align: right;">₹{snapshot.UpiCollected:N2}</td></tr>
                    <tr><td>Transferred to City Ledger</td><td style="text-align: right;">₹{snapshot.CityLedgerTransferred:N2}</td></tr>
                </tbody>
            </table>
            """,
            totalsHtml: $"""
            <div style="float: right; width: 320px; font-size: 14px; margin-top: 16px;">
                <div style="display: flex; justify-content: space-between; padding: 4px 0;">
                    <span>Total Gross Revenue:</span>
                    <strong>₹{snapshot.TotalGrossRevenue:N2}</strong>
                </div>
                <div style="display: flex; justify-content: space-between; padding: 8px 0; border-top: 2px solid #7a1020; font-size: 16px; margin-top: 6px;">
                    <span style="font-weight: bold; color: #7a1020;">Total Payments Collected:</span>
                    <strong style="color: #27ae60;">₹{snapshot.TotalPaymentsCollected:N2}</strong>
                </div>
            </div>
            <div style="clear: both;"></div>
            """
        );

        var doc = new DocumentArtifact
        {
            PropertyId = snapshot.PropertyId,
            DocumentType = DocumentTypes.NightAuditSummary,
            DocumentNumber = docNum,
            EntityName = nameof(BusinessDateCloseSnapshot),
            EntityId = snapshotId.ToString(),
            Title = $"Night Audit Close Summary · {snapshot.BusinessDate:dd MMM yyyy}",
            FileName = fileName,
            ContentType = "text/html",
            HtmlContent = html,
            BinaryData = Encoding.UTF8.GetBytes(html),
            SecureToken = Guid.NewGuid().ToString("N"),
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = actor
        };

        _db.DocumentArtifacts.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    public async Task<DocumentArtifact?> GetBySecureTokenAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        return await _db.DocumentArtifacts.FirstOrDefaultAsync(d => d.SecureToken == token && !d.IsVoided);
    }

    public async Task<DocumentArtifact?> GetByIdAsync(int id, int? authorizedPropertyId = null)
    {
        var doc = await _db.DocumentArtifacts.FindAsync(id);
        if (doc == null || doc.IsVoided) return null;
        if (authorizedPropertyId.HasValue && doc.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Document #{id} belongs to Property #{doc.PropertyId}, not authorized Property #{authorizedPropertyId.Value}.");
        }
        return doc;
    }

    public async Task<List<DocumentArtifact>> SearchDocumentsAsync(string? query, string? documentType, int? stayId, int page = 1, int pageSize = 25, int? propertyId = null)
    {
        var q = _db.DocumentArtifacts.AsNoTracking().Where(d => !d.IsVoided);

        if (propertyId.HasValue)
        {
            q = q.Where(d => d.PropertyId == propertyId.Value);
        }

        if (!string.IsNullOrWhiteSpace(documentType))
        {
            q = q.Where(d => d.DocumentType == documentType);
        }

        if (stayId.HasValue)
        {
            q = q.Where(d => d.CheckInId == stayId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var clean = query.Trim().ToLower();
            q = q.Where(d => d.DocumentNumber.ToLower().Contains(clean) ||
                             d.Title.ToLower().Contains(clean) ||
                             d.FileName.ToLower().Contains(clean));
        }

        return await q.OrderByDescending(d => d.GeneratedAt)
                      .Skip((page - 1) * pageSize)
                      .Take(pageSize)
                      .ToListAsync();
    }

    private static string WrapSharannDocument(
        string documentTypeTitle,
        string documentNumber,
        string documentDate,
        string statusBadge,
        string headerDetailsHtml,
        string bodyHtml,
        string totalsHtml,
        string? footerIdentity = null)
    {
        return $$$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{{documentTypeTitle}}} · {{{documentNumber}}}</title>
            <style>
                @page { size: A4; margin: 15mm 15mm 15mm 15mm; }
                * { box-sizing: border-box; }
                body {
                    font-family: 'Plus Jakarta Sans', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif;
                    background: #f2eee8;
                    color: #2b221b;
                    margin: 0;
                    padding: 28px 18px;
                    line-height: 1.5;
                }
                .doc-container {
                    max-width: 820px;
                    margin: 0 auto;
                    background: #ffffff;
                    padding: 34px 38px;
                    border: 1px solid #e6ddcf;
                    box-shadow: 0 12px 34px rgba(48, 31, 22, .09);
                }
                .doc-brand-header {
                    display: flex;
                    justify-content: space-between;
                    align-items: center;
                    border-bottom: 2px solid #b8863b;
                    padding-bottom: 16px;
                    margin-bottom: 20px;
                }
                .doc-logo-area h1 {
                    font-family: 'Georgia', serif;
                    font-size: 26px;
                    color: #7a1020;
                    margin: 0;
                    letter-spacing: 1.5px;
                    font-weight: normal;
                }
                .doc-logo-area p {
                    margin: 2px 0 0 0;
                    font-size: 11px;
                    letter-spacing: 2px;
                    text-transform: uppercase;
                    color: #8c7d6e;
                }
                .doc-title-area {
                    text-align: right;
                }
                .doc-type-badge {
                    display: inline-block;
                    background: #7a1020;
                    color: #ffffff;
                    font-size: 12px;
                    font-weight: bold;
                    letter-spacing: 1.5px;
                    padding: 5px 12px;
                    border-radius: 3px;
                    text-transform: uppercase;
                }
                .doc-num {
                    font-size: 14px;
                    color: #665c52;
                    margin-top: 4px;
                }
                .doc-meta-grid {
                    display: grid;
                    grid-template-columns: 1fr 1fr;
                    gap: 24px;
                    background: #fbf9f5;
                    border: 1px solid #ebdcc8;
                    border-radius: 6px;
                    padding: 16px 20px;
                    margin-bottom: 24px;
                    font-size: 13px;
                }
                .doc-table {
                    width: 100%;
                    border-collapse: collapse;
                    margin-top: 10px;
                    margin-bottom: 20px;
                    font-size: 13px;
                }
                .doc-table th {
                    background: #f4ede2;
                    color: #4a3e35;
                    font-weight: bold;
                    padding: 10px 12px;
                    border-bottom: 1px solid #d9c8b3;
                    text-align: left;
                }
                .doc-table td {
                    padding: 10px 12px;
                    border-bottom: 1px solid #ebdcc8;
                    color: #2b221b;
                    vertical-align: top;
                }
                .doc-body { overflow-wrap: anywhere; }
                .doc-totals { display: flow-root; }
                .doc-table thead { display: table-header-group; }
                .doc-table tr, .doc-meta-grid, .doc-footer { break-inside: avoid; }
                .doc-footer {
                    margin-top: 40px;
                    padding-top: 16px;
                    border-top: 1px solid #d9c8b3;
                    font-size: 11px;
                    color: #8c7d6e;
                    display: flex;
                    justify-content: space-between;
                }
                @media print {
                    body { padding: 0; background: #fff; print-color-adjust: exact; -webkit-print-color-adjust: exact; }
                    .doc-container { max-width: none; border: 0; padding: 0; box-shadow: none; }
                    .no-print { display: none !important; }
                }
                @media (max-width: 700px) {
                    body { padding: 12px; }
                    .doc-container { padding: 20px 16px; }
                    .doc-brand-header { align-items: flex-start; gap: 16px; flex-wrap: wrap; }
                    .doc-title-area { text-align: left; }
                    .doc-meta-grid { grid-template-columns: 1fr; gap: 12px; }
                    .doc-table { font-size: 11px; }
                    .doc-table th, .doc-table td { padding: 7px 5px; }
                    .doc-footer { display: block; }
                }
            </style>
        </head>
        <body>
            <div class="doc-container">
                <div class="doc-brand-header">
                    <div class="doc-logo-area">
                        <h1>SHARANN</h1>
                        <p>Palace &amp; Resorts &bull; Modern Indian Luxury</p>
                    </div>
                    <div class="doc-title-area">
                        <div class="doc-type-badge">{{{documentTypeTitle}}}</div>
                        <div class="doc-num">No: <strong>{{{documentNumber}}}</strong> &bull; Date: {{{documentDate}}}</div>
                    </div>
                </div>

                <div class="doc-meta-grid">
                    {{{headerDetailsHtml}}}
                </div>

                <div class="doc-body">
                    {{{bodyHtml}}}
                </div>

                <div class="doc-totals">
                    {{{totalsHtml}}}
                </div>

                <div class="doc-footer">
                    <div>{{{footerIdentity ?? "Property document"}}}</div>
                    <div>Generated by SharannOS</div>
                </div>
            </div>
        </body>
        </html>
        """;
    }
}
