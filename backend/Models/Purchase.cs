using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models
{
    public class Purchase
    {
        public int Id { get; set; }
        public int PropertyId { get; set; } = 1;

        [Required]
        public string Supplier { get; set; } = string.Empty;

        [Required]
        public string PurchaseAccount { get; set; } = string.Empty;

        public string Store { get; set; } = string.Empty;
        public string Grn { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; } = DateTime.Today;
        public string PurchaseInvoiceNo { get; set; } = string.Empty;
        public DateTime? DueDate { get; set; }
        public string PaymentStatus { get; set; } = "Unpaid";
        public decimal AmountPaid { get; set; }
        public DateTime? PaidAt { get; set; }
        public string PaidBy { get; set; } = string.Empty;
        public string LastPaymentReference { get; set; } = string.Empty;
        public string SpecialNotes { get; set; } = string.Empty;
        public decimal SubTotal { get; set; }
        public decimal TaxTotal { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal OtherCharges { get; set; }
        public decimal Total { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public List<PurchaseItem> Items { get; set; } = new();

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public decimal OutstandingBalance => Math.Max(0m, Total - AmountPaid);
    }

    public class PurchaseItem
    {
        public int Id { get; set; }
        public int PurchaseId { get; set; }
        public Purchase? Purchase { get; set; }

        [Required]
        public string ItemName { get; set; } = string.Empty;

        public decimal Quantity { get; set; }
        public string Unit { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Amount { get; set; }
    }
}
