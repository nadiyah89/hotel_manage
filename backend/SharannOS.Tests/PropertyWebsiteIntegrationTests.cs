using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Models;

namespace SharannOS.Tests;

public class PropertyWebsiteIntegrationTests
{
    [Theory]
    [InlineData("https://a1.sharann.example", "https://a1.sharann.example/")]
    [InlineData(" https://a2.sharann.example/path?campaign=direct ", "https://a2.sharann.example/path?campaign=direct")]
    public void WebsiteValidator_AcceptsExternalHttpsUrls(string input, string expected)
    {
        var ok = PropertyWebsiteUrlValidator.TryNormalize(input, out var normalized, out var error);

        Assert.True(ok, error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("http://a1.sharann.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://localhost:5068")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://10.1.2.3")]
    [InlineData("https://192.168.1.10")]
    [InlineData("https://172.16.10.10")]
    [InlineData("https://hotel.internal")]
    [InlineData("https://user:password@example.com")]
    public void WebsiteValidator_RejectsUnsafeOrInternalUrls(string input)
    {
        var ok = PropertyWebsiteUrlValidator.TryNormalize(input, out var normalized, out var error);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void CompanyProfile_Web_RemainsPropertyScopedWebsiteStorage()
    {
        var profile = new CompanyProfile
        {
            PropertyId = 42,
            HotelName = "A1 Palace",
            Address = "Lake Road",
            Web = "https://a1.sharann.example/"
        };

        Assert.Equal(42, profile.PropertyId);
        Assert.Equal("https://a1.sharann.example/", profile.Web);
    }
}
