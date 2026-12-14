using Microsoft.AspNetCore.Http;

namespace Dotnetdashboard.Application.Billing;

public static class InvoiceHttpWorkflow
{
    // Ownership and live authorization must already have succeeded in the controller.
    public static async Task<InvoiceViewModel?> ResolveAsync(string method,
        Func<Task<InvoiceViewModel?>> readIssued, Func<Task<InvoiceViewModel>> issue)
    {
        if (HttpMethods.IsGet(method)) return await readIssued();
        if (HttpMethods.IsPost(method)) return await issue();
        throw new InvalidOperationException("Invoice issuance requires POST; retrieval requires GET.");
    }
}
