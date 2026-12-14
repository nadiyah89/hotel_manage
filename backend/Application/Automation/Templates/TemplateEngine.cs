using System.Text.RegularExpressions;
using Dotnetdashboard.Domain.Automation;

namespace Dotnetdashboard.Application.Automation.Templates;

public class TemplateEngine : ITemplateEngine
{
    private readonly Dictionary<string, AutomationTemplateDefinition> _templates = new(StringComparer.OrdinalIgnoreCase);

    public TemplateEngine()
    {
        RegisterDefaultTemplates();
    }

    public IReadOnlyList<AutomationTemplateDefinition> GetAllTemplates() => _templates.Values.ToList();

    public AutomationTemplateDefinition? GetTemplate(string key) =>
        _templates.TryGetValue(key, out var t) ? t : null;

    public RenderedMessage Render(string templateKey, IDictionary<string, string> variables)
    {
        var template = GetTemplate(templateKey);
        if (template == null)
        {
            return new RenderedMessage
            {
                Subject = "Notification from Sharann Luxury Palace",
                HtmlBody = "<p>Notice from Sharann Luxury Palace & Resorts.</p>",
                PlainTextBody = "Notice from Sharann Luxury Palace & Resorts.",
                WhatsAppText = "Notice from Sharann Luxury Palace & Resorts.",
                InAppText = "Notice from Sharann Luxury Palace & Resorts."
            };
        }

        var subject = ReplacePlaceholders(template.EmailSubjectTemplate, variables);
        var bodyHtml = ReplacePlaceholders(template.EmailBodyBodyWrapped(template.EmailBodyTemplate), variables);
        var plainText = StripHtml(ReplacePlaceholders(template.EmailBodyTemplate, variables));
        var wa = ReplacePlaceholders(template.WhatsAppTemplate, variables);
        var inApp = ReplacePlaceholders(template.InAppTemplate, variables);

        return new RenderedMessage
        {
            Subject = subject,
            HtmlBody = bodyHtml,
            PlainTextBody = plainText,
            WhatsAppText = wa,
            InAppText = inApp
        };
    }

    public RenderedMessage Preview(string templateKey, IDictionary<string, string>? sampleOverrides = null)
    {
        var sampleVars = GetDefaultSampleVariables();
        if (sampleOverrides != null)
        {
            foreach (var kvp in sampleOverrides)
            {
                sampleVars[kvp.Key] = kvp.Value;
            }
        }
        return Render(templateKey, sampleVars);
    }

    private static string ReplacePlaceholders(string template, IDictionary<string, string> variables)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;

        return Regex.Replace(template, @"\{\{([a-zA-Z0-9_]+)\}\}", match =>
        {
            var key = match.Groups[1].Value;
            return variables.TryGetValue(key, out var val) ? val : match.Value;
        });
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        var text = Regex.Replace(html, "<.*?>", string.Empty);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private static Dictionary<string, string> GetDefaultSampleVariables() => new(StringComparer.OrdinalIgnoreCase)
    {
        { "HotelName", "Sharann Luxury Palace & Resorts" },
        { "GuestName", "Maharaja Vikramaditya" },
        { "BookingNumber", "SH-BK-8821" },
        { "RoomNumber", "302" },
        { "RoomCategory", "Royal Lakeview Suite" },
        { "CheckInDate", "24 Sep 2026" },
        { "CheckOutDate", "27 Sep 2026" },
        { "Adults", "2" },
        { "Children", "1" },
        { "InvoiceNumber", "SH-INV-00104" },
        { "InvoiceAmount", "₹48,250.00" },
        { "PaymentAmount", "₹15,000.00" },
        { "ReceiptNumber", "SH-RCP-2094" },
        { "PaymentMethod", "UPI / Cashfree" },
        { "OrderNumber", "IRD-449" },
        { "OrderAmount", "₹2,150.00" },
        { "ServiceTitle", "In-Room Afternoon High Tea Service" },
        { "PickupTime", "10:30 AM" },
        { "DriverName", "Rajesh Sharma" },
        { "VehicleModel", "Luxury Sedan" },
        { "GuestServicesUrl", "https://stay.sharann.com/portal?key=SAMPLE_KEY" },
        { "DocumentSecureUrl", "https://pms.sharann.com/documents/view/SAMPLE_TOKEN" }
    };

    private void RegisterDefaultTemplates()
    {
        Register(new AutomationTemplateDefinition
        {
            Key = "BookingConfirmed",
            Name = "Booking Confirmation",
            Category = "Reservations",
            DefaultDocumentType = DocumentTypes.BookingConfirmation,
            EmailSubjectTemplate = "Reservation Confirmed · {{GuestName}} · {{BookingNumber}} · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Your Stay is Confirmed</h2>
            <p>Dear {{GuestName}},</p>
            <p>We are delighted to confirm your upcoming reservation at <strong>{{HotelName}}</strong>.</p>
            <div style="background-color: #fcf9f5; border-left: 4px solid #b8863b; padding: 16px; margin: 20px 0; border-radius: 4px;">
                <p style="margin: 4px 0;"><strong>Booking Reference:</strong> {{BookingNumber}}</p>
                <p style="margin: 4px 0;"><strong>Accommodation:</strong> {{RoomCategory}}</p>
                <p style="margin: 4px 0;"><strong>Arrival:</strong> {{CheckInDate}}</p>
                <p style="margin: 4px 0;"><strong>Departure:</strong> {{CheckOutDate}}</p>
                <p style="margin: 4px 0;"><strong>Guests:</strong> {{Adults}} Adult(s), {{Children}} Child(ren)</p>
            </div>
            <p>Your official booking confirmation document is attached. Our concierge remains at your disposal prior to arrival.</p>
            """,
            WhatsAppTemplate = "Namaste {{GuestName}}! Your reservation {{BookingNumber}} at {{HotelName}} is confirmed for {{CheckInDate}} to {{CheckOutDate}} ({{RoomCategory}}). View confirmation: {{DocumentSecureUrl}}",
            InAppTemplate = "Reservation {{BookingNumber}} confirmed for {{GuestName}} ({{CheckInDate}} - {{CheckOutDate}}).",
            SupportedVariables = ["GuestName", "BookingNumber", "HotelName", "RoomCategory", "CheckInDate", "CheckOutDate", "Adults", "Children", "DocumentSecureUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "PreArrivalReminder",
            Name = "Pre-Arrival Welcome & Reminder",
            Category = "Reservations",
            EmailSubjectTemplate = "Anticipating Your Arrival · {{BookingNumber}} · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">We Await Your Arrival</h2>
            <p>Dear {{GuestName}},</p>
            <p>We look forward to welcoming you to {{HotelName}} on <strong>{{CheckInDate}}</strong>.</p>
            <p>To ensure a seamless check-in experience, you may explore dining reservations, airport transfers, and bespoke concierge experiences through our Guest Services portal below:</p>
            <p style="text-align: center; margin: 24px 0;">
                <a href="{{GuestServicesUrl}}" style="background: #7a1020; color: #ffffff; padding: 12px 24px; text-decoration: none; border-radius: 4px; font-weight: bold; display: inline-block;">Access Guest Services</a>
            </p>
            """,
            WhatsAppTemplate = "Namaste {{GuestName}}, we eagerly await your arrival at {{HotelName}} on {{CheckInDate}}. Prepare your stay and arrange services here: {{GuestServicesUrl}}",
            InAppTemplate = "Pre-arrival notice sent to {{GuestName}} for stay beginning {{CheckInDate}}.",
            SupportedVariables = ["GuestName", "BookingNumber", "HotelName", "CheckInDate", "GuestServicesUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "GuestWelcome",
            Name = "Check-In Welcome",
            Category = "Front Office",
            EmailSubjectTemplate = "Welcome to {{HotelName}} · Room {{RoomNumber}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Welcome to {{HotelName}}</h2>
            <p>Dear {{GuestName}},</p>
            <p>It is our profound privilege to welcome you to <strong>Room {{RoomNumber}}</strong>.</p>
            <p>During your stay, all palace dining, in-room service, spa rituals, and concierge assistance are accessible directly from your personal device:</p>
            <p style="text-align: center; margin: 24px 0;">
                <a href="{{GuestServicesUrl}}" style="background: #7a1020; color: #ffffff; padding: 12px 24px; text-decoration: none; border-radius: 4px; font-weight: bold; display: inline-block;">Open In-Room Guest Portal</a>
            </p>
            <p>Should you require any immediate assistance, simply dial '9' from your room telephone.</p>
            """,
            WhatsAppTemplate = "Welcome to {{HotelName}}, {{GuestName}}! We hope you enjoy your stay in Room {{RoomNumber}}. Access in-room dining and guest services here: {{GuestServicesUrl}}",
            InAppTemplate = "Guest {{GuestName}} checked in to Room {{RoomNumber}}.",
            SupportedVariables = ["GuestName", "RoomNumber", "HotelName", "GuestServicesUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "PaymentReceipt",
            Name = "Payment Receipt",
            Category = "Finance",
            DefaultDocumentType = DocumentTypes.PaymentReceipt,
            EmailSubjectTemplate = "Payment Receipt · {{ReceiptNumber}} · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Payment Acknowledgment</h2>
            <p>Dear {{GuestName}},</p>
            <p>We gratefully acknowledge receipt of your payment for <strong>{{PaymentAmount}}</strong>.</p>
            <div style="background-color: #fcf9f5; border-left: 4px solid #b8863b; padding: 16px; margin: 20px 0; border-radius: 4px;">
                <p style="margin: 4px 0;"><strong>Receipt Number:</strong> {{ReceiptNumber}}</p>
                <p style="margin: 4px 0;"><strong>Amount Paid:</strong> {{PaymentAmount}}</p>
                <p style="margin: 4px 0;"><strong>Payment Method:</strong> {{PaymentMethod}}</p>
                <p style="margin: 4px 0;"><strong>Room / Reference:</strong> {{RoomNumber}}</p>
            </div>
            <p>Your official payment receipt is attached for your records.</p>
            """,
            WhatsAppTemplate = "Payment acknowledged: {{PaymentAmount}} received for {{GuestName}} (Receipt: {{ReceiptNumber}}, Room: {{RoomNumber}}). View receipt: {{DocumentSecureUrl}}",
            InAppTemplate = "Payment of {{PaymentAmount}} recorded for {{GuestName}} (Receipt #{{ReceiptNumber}}).",
            SupportedVariables = ["GuestName", "ReceiptNumber", "PaymentAmount", "PaymentMethod", "RoomNumber", "HotelName", "DocumentSecureUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "InvoiceIssued",
            Name = "Tax Invoice Delivery",
            Category = "Finance",
            DefaultDocumentType = DocumentTypes.TaxInvoice,
            EmailSubjectTemplate = "Tax Invoice · {{InvoiceNumber}} · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Official Tax Invoice</h2>
            <p>Dear {{GuestName}},</p>
            <p>Please find attached the official GST Tax Invoice <strong>{{InvoiceNumber}}</strong> issued by {{HotelName}}.</p>
            <div style="background-color: #fcf9f5; border-left: 4px solid #b8863b; padding: 16px; margin: 20px 0; border-radius: 4px;">
                <p style="margin: 4px 0;"><strong>Invoice Number:</strong> {{InvoiceNumber}}</p>
                <p style="margin: 4px 0;"><strong>Total Invoiced:</strong> {{InvoiceAmount}}</p>
                <p style="margin: 4px 0;"><strong>Stay Period:</strong> {{CheckInDate}} to {{CheckOutDate}}</p>
            </div>
            <p>The complete tax invoice document is attached as a PDF/document artifact.</p>
            """,
            WhatsAppTemplate = "Your official tax invoice {{InvoiceNumber}} for {{InvoiceAmount}} from {{HotelName}} is ready. View invoice: {{DocumentSecureUrl}}",
            InAppTemplate = "Tax Invoice {{InvoiceNumber}} ({{InvoiceAmount}}) issued for {{GuestName}}.",
            SupportedVariables = ["GuestName", "InvoiceNumber", "InvoiceAmount", "CheckInDate", "CheckOutDate", "HotelName", "DocumentSecureUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "CheckoutThankYou",
            Name = "Check-Out & Thank You",
            Category = "Front Office",
            DefaultDocumentType = DocumentTypes.TaxInvoice,
            EmailSubjectTemplate = "Thank You for Staying with Us · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Thank You for Visiting</h2>
            <p>Dear {{GuestName}},</p>
            <p>It was our distinct honor to host you at <strong>{{HotelName}}</strong>.</p>
            <p>Your departure checkout has been finalized and your final stay statement and tax invoice are attached for your accounting records.</p>
            <p>We trust your journey was memorable and hope to welcome you back soon.</p>
            """,
            WhatsAppTemplate = "Thank you for staying at {{HotelName}}, {{GuestName}}! Your departure is complete. View your final invoice and stay statement: {{DocumentSecureUrl}}",
            InAppTemplate = "Check-out completed for {{GuestName}} (Room {{RoomNumber}}). Final documents delivered.",
            SupportedVariables = ["GuestName", "RoomNumber", "HotelName", "DocumentSecureUrl"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "FoodOrderConfirmed",
            Name = "In-Room Dining Order Confirmed",
            Category = "Food & Beverage",
            DefaultDocumentType = DocumentTypes.FoodOrderReceipt,
            EmailSubjectTemplate = "In-Room Dining Order Confirmed · {{OrderNumber}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Order Confirmed</h2>
            <p>Dear {{GuestName}},</p>
            <p>Your culinary order <strong>{{OrderNumber}}</strong> has been accepted by the Maharaja Pavilion culinary atelier and is being prepared with utmost care.</p>
            <p><strong>Total:</strong> {{OrderAmount}} &bull; <strong>Delivery to:</strong> Room {{RoomNumber}}</p>
            """,
            WhatsAppTemplate = "Order {{OrderNumber}} confirmed for Room {{RoomNumber}} ({{OrderAmount}}). The kitchen has begun preparation.",
            InAppTemplate = "Dining order {{OrderNumber}} confirmed for Room {{RoomNumber}}.",
            SupportedVariables = ["GuestName", "OrderNumber", "OrderAmount", "RoomNumber"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "FoodOrderDelivered",
            Name = "In-Room Dining Delivered",
            Category = "Food & Beverage",
            EmailSubjectTemplate = "In-Room Dining Delivered · {{OrderNumber}}",
            EmailBodyTemplate = """
            <p>Dear {{GuestName}},</p>
            <p>Your culinary order <strong>{{OrderNumber}}</strong> has been delivered to Room {{RoomNumber}}. We wish you a delightful dining experience.</p>
            """,
            WhatsAppTemplate = "Your order {{OrderNumber}} has been delivered to Room {{RoomNumber}}. Bon appetit!",
            InAppTemplate = "Order {{OrderNumber}} marked delivered to Room {{RoomNumber}}.",
            SupportedVariables = ["GuestName", "OrderNumber", "RoomNumber"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "TransportConfirmed",
            Name = "Chauffeured Transfer Confirmed",
            Category = "Concierge",
            DefaultDocumentType = DocumentTypes.TransportBill,
            EmailSubjectTemplate = "Chauffeured Transfer Scheduled · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Chauffeured Transport Confirmed</h2>
            <p>Dear {{GuestName}},</p>
            <p>Your chauffeured transfer has been arranged for <strong>{{PickupTime}}</strong>.</p>
            <div style="background-color: #fcf9f5; border-left: 4px solid #b8863b; padding: 16px; margin: 20px 0; border-radius: 4px;">
                <p style="margin: 4px 0;"><strong>Vehicle:</strong> {{VehicleModel}}</p>
                <p style="margin: 4px 0;"><strong>Chauffeur:</strong> {{DriverName}}</p>
                <p style="margin: 4px 0;"><strong>Pickup Time:</strong> {{PickupTime}}</p>
            </div>
            """,
            WhatsAppTemplate = "Chauffeured transfer confirmed for {{GuestName}}: {{PickupTime}} with chauffeur {{DriverName}} ({{VehicleModel}}).",
            InAppTemplate = "Transport scheduled for {{GuestName}} at {{PickupTime}}.",
            SupportedVariables = ["GuestName", "PickupTime", "DriverName", "VehicleModel", "HotelName"]
        });

        Register(new AutomationTemplateDefinition
        {
            Key = "NightAuditSummary",
            Name = "Night Audit Summary (Staff)",
            Category = "Administration",
            DefaultDocumentType = DocumentTypes.NightAuditSummary,
            EmailSubjectTemplate = "Night Audit Daily Summary · {{CheckInDate}} · {{HotelName}}",
            EmailBodyTemplate = """
            <h2 style="color: #7a1020; font-family: 'Georgia', serif; margin-top:0;">Night Audit Completed</h2>
            <p>The hotel business date has rolled successfully.</p>
            <p><strong>Business Date:</strong> {{CheckInDate}} &bull; <strong>Status:</strong> Balanced & Reconciled</p>
            <p>The detailed audit snapshot has been archived into the Document Center.</p>
            """,
            WhatsAppTemplate = "Night Audit Completed for {{HotelName}} on {{CheckInDate}}. Revenue and room ledgers balanced.",
            InAppTemplate = "Night audit completed successfully for {{CheckInDate}}.",
            SupportedVariables = ["CheckInDate", "HotelName"]
        });
    }

    private void Register(AutomationTemplateDefinition template)
    {
        _templates[template.Key] = template;
    }
}

public static class TemplateExtensions
{
    public static string EmailBodyBodyWrapped(this AutomationTemplateDefinition def, string innerContent)
    {
        return $$$"""
        <!DOCTYPE html>
        <html>
        <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <style>
                body {{ font-family: 'Plus Jakarta Sans', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; background-color: #f8f6f0; color: #221c17; margin: 0; padding: 24px; }}
                .email-card {{ max-width: 640px; margin: 0 auto; background: #ffffff; border-radius: 8px; overflow: hidden; border: 1px solid #e7ded0; box-shadow: 0 4px 16px rgba(0,0,0,0.05); }}
                .email-header {{ background: #7a1020; padding: 28px 32px; text-align: center; border-bottom: 3px solid #b8863b; }}
                .email-header h1 {{ color: #ffffff; font-family: 'Georgia', serif; font-size: 24px; margin: 0; letter-spacing: 1px; font-weight: normal; }}
                .email-header p {{ color: #d7b77c; font-size: 12px; margin: 4px 0 0 0; text-transform: uppercase; letter-spacing: 2px; }}
                .email-body {{ padding: 32px; font-size: 15px; line-height: 1.6; color: #332a24; }}
                .email-footer {{ background: #fdfaf6; padding: 20px 32px; text-align: center; font-size: 12px; color: #8c7d6e; border-top: 1px solid #ede3d5; }}
            </style>
        </head>
        <body>
            <div class="email-card">
                <div class="email-header">
                    <h1>SHARANN</h1>
                    <p>Palace &amp; Resorts &bull; Modern Indian Luxury</p>
                </div>
                <div class="email-body">
                    {{{innerContent}}}
                </div>
                <div class="email-footer">
                    &copy; 2026 Sharann Luxury Palace &amp; Resorts. All rights reserved.<br>
                    This is an automated communication dispatched by SharannOS Automation Engine.
                </div>
            </div>
        </body>
        </html>
        """;
    }
}
