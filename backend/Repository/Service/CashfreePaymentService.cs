using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dotnetdashboard.Models;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Repository.Service
{
    public class CashfreePaymentService
    {
        private readonly HttpClient _httpClient;
        private readonly CashfreeOptions _options;

        public CashfreePaymentService(HttpClient httpClient, IOptions<CashfreeOptions> options)
        {
            _httpClient = httpClient;
            _options = options.Value;
        }

        public bool IsConfigured =>
            _options.Enabled &&
            !string.IsNullOrWhiteSpace(_options.ClientId) &&
            !string.IsNullOrWhiteSpace(_options.ClientSecret);

        public string MerchantAccountId => _options.ClientId;
        public bool RefundsAvailable => IsConfigured && _options.RefundsEnabled;

        public string CheckoutMode => _options.Environment.Equals("production", StringComparison.OrdinalIgnoreCase)
            ? "production"
            : "sandbox";

        public async Task<CashfreeCreateOrderResult?> CreateOrderAsync(FoodOrder order, string returnUrl)
        {
            if (!IsConfigured)
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/orders");
            AddHeaders(request, idempotencyKey: Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(order.CashfreeOrderId)))[..32]);

            request.Content = JsonContent.Create(new
            {
                order_id = order.CashfreeOrderId,
                order_amount = order.TotalAmount,
                order_currency = "INR",
                customer_details = new
                {
                    customer_id = $"guest_{order.Id}",
                    customer_name = order.GuestName,
                    customer_phone = order.MobileNo
                },
                order_meta = new
                {
                    return_url = returnUrl
                },
                order_note = $"Room {order.RoomName} food order"
            });

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<CashfreeCreateOrderResult>();
        }

        public async Task<CashfreeCreateOrderResult?> CreateReservationOrderAsync(
            string providerOrderId, decimal amount, string guestName, string mobileNo,
            string email, string returnUrl, string notifyUrl)
        {
            if (!IsConfigured || amount <= 0 || string.IsNullOrWhiteSpace(providerOrderId))
                return null;

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/orders");
            AddHeaders(request, idempotencyKey: Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(providerOrderId)))[..32]);
            var customerDetails = new Dictionary<string, object>
            {
                ["customer_id"] = providerOrderId,
                ["customer_name"] = guestName,
                ["customer_phone"] = mobileNo
            };
            if (!string.IsNullOrWhiteSpace(email))
                customerDetails["customer_email"] = email;

            request.Content = JsonContent.Create(new
            {
                order_id = providerOrderId,
                order_amount = amount,
                order_currency = "INR",
                customer_details = customerDetails,
                order_meta = new { return_url = returnUrl, notify_url = notifyUrl },
                order_note = "SharannOS reservation"
            });

            using var response = await _httpClient.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CashfreeCreateOrderResult>()
                : null;
        }

        public async Task<CashfreeOrderStatusResult?> GetOrderAsync(string cashfreeOrderId)
        {
            if (!IsConfigured || string.IsNullOrWhiteSpace(cashfreeOrderId))
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/orders/{cashfreeOrderId}");
            AddHeaders(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<CashfreeOrderStatusResult>();
        }

        public async Task<CashfreeRefundResult?> CreateRefundAsync(
            string orderId, string refundId, decimal amount, string note)
        {
            if (!RefundsAvailable || amount <= 0) return null;
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{BaseUrl}/orders/{Uri.EscapeDataString(orderId)}/refunds");
            AddHeaders(request, Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(refundId)))[..32]);
            request.Content = JsonContent.Create(new
            {
                refund_amount = amount,
                refund_id = refundId,
                refund_note = note,
                refund_speed = "STANDARD"
            });
            using var response = await _httpClient.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CashfreeRefundResult>()
                : null;
        }

        public async Task<CashfreeRefundResult?> GetRefundAsync(string orderId, string refundId)
        {
            if (!RefundsAvailable) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{BaseUrl}/orders/{Uri.EscapeDataString(orderId)}/refunds/{Uri.EscapeDataString(refundId)}");
            AddHeaders(request);
            using var response = await _httpClient.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CashfreeRefundResult>()
                : null;
        }

        private string BaseUrl => _options.Environment.Equals("production", StringComparison.OrdinalIgnoreCase)
            ? "https://api.cashfree.com/pg"
            : "https://sandbox.cashfree.com/pg";

        private void AddHeaders(HttpRequestMessage request, string? idempotencyKey = null)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("x-api-version", _options.ApiVersion);
            request.Headers.TryAddWithoutValidation("x-client-id", _options.ClientId);
            request.Headers.TryAddWithoutValidation("x-client-secret", _options.ClientSecret);
            request.Headers.TryAddWithoutValidation("x-request-id", Guid.NewGuid().ToString("N"));

            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                request.Headers.TryAddWithoutValidation("x-idempotency-key", idempotencyKey);
            }
        }

        public bool VerifyWebhookSignature(string signature, string rawBody, string? timestamp = null)
        {
            if (!IsConfigured || string.IsNullOrWhiteSpace(signature) ||
                string.IsNullOrWhiteSpace(timestamp) || string.IsNullOrWhiteSpace(rawBody))
            {
                return false;
            }

            try
            {
                var secretBytes = System.Text.Encoding.UTF8.GetBytes(_options.ClientSecret);
                using var hmac = new System.Security.Cryptography.HMACSHA256(secretBytes);

                var expected = hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(timestamp + rawBody));
                var supplied = Convert.FromBase64String(signature);
                return supplied.Length == expected.Length &&
                       System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(supplied, expected);
            }
            catch
            {
                return false;
            }
        }
    }

    public class CashfreeCreateOrderResult
    {
        [JsonPropertyName("order_id")]
        public string OrderId { get; set; } = string.Empty;

        [JsonPropertyName("payment_session_id")]
        public string PaymentSessionId { get; set; } = string.Empty;

        [JsonPropertyName("order_status")]
        public string OrderStatus { get; set; } = string.Empty;
    }

    public class CashfreeOrderStatusResult
    {
        [JsonPropertyName("order_id")]
        public string OrderId { get; set; } = string.Empty;

        [JsonPropertyName("order_status")]
        public string OrderStatus { get; set; } = string.Empty;

        [JsonPropertyName("cf_order_id")]
        public string CashfreeOrderId { get; set; } = string.Empty;
    }

    public sealed class CashfreeRefundResult
    {
        [JsonPropertyName("order_id")]
        public string OrderId { get; set; } = string.Empty;
        [JsonPropertyName("refund_id")]
        public string RefundId { get; set; } = string.Empty;
        [JsonPropertyName("cf_refund_id")]
        public string ProviderRefundReference { get; set; } = string.Empty;
        [JsonPropertyName("cf_payment_id")]
        public JsonElement PaymentReference { get; set; }
        [JsonPropertyName("refund_amount")]
        public decimal Amount { get; set; }
        [JsonPropertyName("refund_currency")]
        public string Currency { get; set; } = string.Empty;
        [JsonPropertyName("refund_status")]
        public string Status { get; set; } = string.Empty;
        [JsonPropertyName("refund_arn")]
        public string? Arn { get; set; }
    }
}
