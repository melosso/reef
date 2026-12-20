using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Core.TemplateEngines;

namespace Reef.Tests.Templates;

public class OrderUpdateTemplateTests
{
    [Fact]
    public async Task RendersPickupDetailsAndItems()
    {
        var template = await File.ReadAllTextAsync(
            Path.Combine(ScriptTemplateExamplesTests.FindTemplatesDir(), "WooCommerce_-_Email_Order_Update.ScribanTemplate.html"),
            TestContext.Current.CancellationToken);
        var row = new Dictionary<string, object>
        {
            ["order_number"] = "WOO-2025-00089",
            ["customer_name"] = "Maria",
            ["company"] = "Your TechStore",
            ["company_logo_url"] = "",
            ["company_address"] = "Kurfürstendamm 123, 10711 Berlin, Germany",
            ["support_email"] = "support@example.de",
            ["sender_name"] = "The TechStore Team",
            ["year"] = 2026,
            ["pickup_location_name"] = "TechStore Berlin",
            ["pickup_address"] = "Kurfürstendamm 123, 10711 Berlin",
            ["pickup_hours"] = "Mon-Sat 10:00-19:00",
            ["pickup_instructions"] = "Bring your order number and ID.",
            ["directions_url"] = "https://example.de/route",
            ["items_json"] = """[{"product_name":"Ultra HD 4K Webcam Pro","sku":"CAM-4K-PRO-001","quantity":"1"},{"product_name":"Premium USB-C Cable (3-pack)","sku":"CABLE-USBC-3PK","quantity":"2"}]"""
        };

        var html = await new ScribanTemplateEngine(new ConfigurationBuilder().Build()).TransformAsync([row], template);

        html.Should().Contain("Your order WOO-2025-00089 is ready for pickup").And.Contain("Hi Maria,").And.Contain("SKU: CAM-4K-PRO-001")
            .And.Contain("TechStore Berlin").And.Contain("Mon-Sat 10:00-19:00").And.Contain("Bring your order number and ID.").And.Contain("https://example.de/route");
        html.Should().NotContain("<img").And.NotContain("{{");
    }
}
