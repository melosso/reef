using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Reef.Core.TemplateEngines;

namespace Reef.Tests.Templates;

public class OrderConfirmationTemplateTests
{
    [Fact]
    public async Task RendersOrderWithTotalsAndAddresses()
    {
        const string address = """{"name":"Maria Müller","street":"Kaiserdamm 42","city":"Berlin","state":"","postal":"14057","country":"Germany"}""";
        var template = await File.ReadAllTextAsync(
            Path.Combine(ScriptTemplateExamplesTests.FindTemplatesDir(), "WooCommerce_-_Email_Order_Confirmation.ScribanTemplate.html"),
            TestContext.Current.CancellationToken);
        var row = new Dictionary<string, object>
        {
            ["order_number"] = "WOO-2025-00089",
            ["order_date"] = "2026-12-20",
            ["order_status"] = "COMPLETED",
            ["customer_name"] = "Maria",
            ["company"] = "Your TechStore",
            ["company_logo_url"] = "",
            ["company_address"] = "Kurfürstendamm 123, 10711 Berlin, Germany",
            ["support_email"] = "support@example.de",
            ["sender_name"] = "The TechStore Team",
            ["year"] = 2026,
            ["estimated_delivery"] = "3-5 business days",
            ["account_url"] = "https://example.de/orders/89",
            ["tracking_url"] = "https://example.de/track",
            ["unsubscribe_url"] = "https://example.de/unsubscribe",
            ["currency_symbol"] = "€",
            ["subtotal"] = "179.96",
            ["discount"] = "0.00",
            ["shipping"] = "15.99",
            ["tax"] = "35.21",
            ["total"] = "231.16",
            ["billing_address_json"] = address,
            ["shipping_address_json"] = address,
            ["items_json"] = """
                [{"product_name":"Ultra HD 4K Webcam Pro","sku":"CAM-4K-PRO-001","attributes":"Color: Black, Resolution: 4K","quantity":"1","unit_price":"89.99","line_total":"89.99"},
                 {"product_name":"Premium USB-C Cable (3-pack)","sku":"CABLE-USBC-3PK","attributes":"Length: 6ft, Color: White","quantity":"2","unit_price":"19.99","line_total":"39.98"}]
                """
        };

        var html = await new ScribanTemplateEngine(new ConfigurationBuilder().Build()).TransformAsync([row], template);

        html.Should().Contain("Your order WOO-2025-00089 is confirmed").And.Contain("Hi Maria,").And.Contain("SKU: CAM-4K-PRO-001")
            .And.Contain("Billing address").And.Contain("Shipping address").And.Contain("Berlin 14057").And.Contain("€231.16");
        html.Should().NotContain("Discount").And.NotContain("<img").And.NotContain("{{");
    }
}
