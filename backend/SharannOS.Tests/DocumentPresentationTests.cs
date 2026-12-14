using Dotnetdashboard.Application.Automation.Documents;
using Xunit;

namespace SharannOS.Tests;

public class DocumentPresentationTests
{
    [Fact]
    public void OlderSavedDocument_GetsValidPrintStylesWithoutChangingStoredContent()
    {
        const string saved = """
            <html><head><style>@page {{ size: A4; }} body {{ padding: 30px; }}</style></head>
            <body><div class="doc-container">Reservation confirmation</div></body></html>
            """;

        var rendered = DocumentHtmlPresenter.Prepare(saved);

        Assert.Contains("@page { size: A4; }", rendered);
        Assert.Contains("body { padding: 30px; }", rendered);
        Assert.Contains("Print or save as PDF", rendered);
        Assert.Contains("@media print", rendered);
        Assert.DoesNotContain("{{", rendered);
        Assert.Equal(rendered, DocumentHtmlPresenter.Prepare(rendered));
        Assert.Contains("body {{", saved);
    }
}
