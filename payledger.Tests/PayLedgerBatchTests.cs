using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using payledger.Data;

namespace payledger.Tests;

public class PayLedgerBatchTests
{
    private const string Secret = "integration-tests-only-secret";

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var config = new ConfigurationBuilder()
    .AddUserSecrets<PayLedgerBatchTests>()
    .AddEnvironmentVariables()
    .Build();
        var connectionString = config.GetConnectionString("TestConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "Configure TestConnection in test project user secrets.");
        Assert.Equal("payledger_test", new NpgsqlConnectionStringBuilder(connectionString).Database);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Webhook:Secret"] = Secret
                }));
        });
    }

    private static void CheckDatabase(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("payledger_test", new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Database);
    }

    private static async Task<HttpResponseMessage> Order(HttpClient client, string key, long amount)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/orders");
        request.Headers.Add("Idempotency-Key", key);
        request.Content = JsonContent.Create(new { amountPaise = amount, currency = "INR" });
        return await client.SendAsync(request);
    }

    private static async Task<Guid> CreateOrder(HttpClient client)
    {
        using var response = await Order(client, Guid.NewGuid().ToString("N"), 1000);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid Id, string Gateway)> CreatePayment(HttpClient client, Guid orderId)
    {
        using var response = await client.PostAsync($"/orders/{orderId}/payments", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (json.RootElement.GetProperty("paymentId").GetGuid(), json.RootElement.GetProperty("gatewayPaymentId").GetString()!);
    }

    private static async Task<HttpResponseMessage> Webhook(HttpClient client, string id, string type, string gateway, long amount = 1000, bool valid = true)
    {
        var payload = $"{id}|{type}|{gateway}|{amount}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/payments");
        request.Headers.Add("X-Webhook-Signature", valid ? signature : new string('0', 64));
        request.Content = JsonContent.Create(new { eventId = id, eventType = type, gatewayPaymentId = gateway, amountPaise = amount });
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task InvalidAmountIsRejected()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        using var response = await Order(client, Guid.NewGuid().ToString("N"), 0);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SameKeyDifferentAmountReturnsConflict()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var key = Guid.NewGuid().ToString("N");
        using var first = await Order(client, key, 1000);
        using var second = await Order(client, key, 2000);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode); Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Orders.CountAsync(o => o.IdempotencyKey == key));
    }

    [Fact]
    public async Task ParallelOrdersWithSameKeyProduceOneOrder()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var key = Guid.NewGuid().ToString("N"); var responses = await Task.WhenAll(Order(client, key, 1000), Order(client, key, 1000));
        try {
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
            using var a = JsonDocument.Parse(await responses[0].Content.ReadAsStringAsync());
            using var b = JsonDocument.Parse(await responses[1].Content.ReadAsStringAsync());
            Assert.Equal(a.RootElement.GetProperty("id").GetGuid(), b.RootElement.GetProperty("id").GetGuid());
            using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Orders.CountAsync(o => o.IdempotencyKey == key));
        } finally { foreach (var r in responses) r.Dispose(); }
    }

    [Fact]
    public async Task InvalidSignatureAndWrongAmountDoNotCapturePayment()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var order = await CreateOrder(client); var payment = await CreatePayment(client, order);
        using var invalid = await Webhook(client, Guid.NewGuid().ToString("N"), "payment.captured", payment.Gateway, valid: false);
        using var wrong = await Webhook(client, Guid.NewGuid().ToString("N"), "payment.captured", payment.Gateway, 2000);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode); Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("Pending", (await db.Payments.SingleAsync(p => p.Id == payment.Id)).Status);
    }

    [Fact]
    public async Task DuplicateWebhookCreatesOneEvent()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var order = await CreateOrder(client); var payment = await CreatePayment(client, order); var id = Guid.NewGuid().ToString("N");
        var responses = await Task.WhenAll(Webhook(client, id, "payment.captured", payment.Gateway), Webhook(client, id, "payment.captured", payment.Gateway));
        try { Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.WebhookEvents.CountAsync(e => e.EventId == id));
        } finally { foreach (var r in responses) r.Dispose(); }
    }

    [Fact]
    public async Task FailedAttemptCanBeRetriedAndCaptured()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var order = await CreateOrder(client); var first = await CreatePayment(client, order);
        using var fail = await Webhook(client, Guid.NewGuid().ToString("N"), "payment.failed", first.Gateway);
        Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        var second = await CreatePayment(client, order);
        using var capture = await Webhook(client, Guid.NewGuid().ToString("N"), "payment.captured", second.Gateway);
        Assert.Equal(HttpStatusCode.OK, capture.StatusCode);
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("Failed", (await db.Payments.SingleAsync(p => p.Id == first.Id)).Status);
        Assert.Equal("Captured", (await db.Payments.SingleAsync(p => p.Id == second.Id)).Status);
        Assert.Equal(payledger.Models.OrderStatus.Paid, (await db.Orders.SingleAsync(o => o.Id == order)).Status);
    }

    [Fact]
    public async Task TwoConcurrentCapturesFlagOneForReview()
    {
        await using var factory = CreateFactory(); using var client = factory.CreateClient(); CheckDatabase(factory);
        var order = await CreateOrder(client); var first = await CreatePayment(client, order); var second = await CreatePayment(client, order);
        var responses = await Task.WhenAll(Webhook(client, Guid.NewGuid().ToString("N"), "payment.captured", first.Gateway), Webhook(client, Guid.NewGuid().ToString("N"), "payment.captured", second.Gateway));
        try { Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payments = await db.Payments.Where(p => p.OrderId == order).ToListAsync();
            Assert.Equal(2, payments.Count); Assert.All(payments, p => Assert.Equal("Captured", p.Status));
            Assert.Single(payments, p => p.RequiresReview);
        } finally { foreach (var r in responses) r.Dispose(); }
    }
}
