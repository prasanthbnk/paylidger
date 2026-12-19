using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using payledger.Data;

namespace payledger.Tests;

public class OrdersIntegrationTests
{
    [Fact]
    public async Task CreateOrder_WithValidRequest_ReturnsCreated()
    {
        // Read secrets belonging to the test project.
        var testConfiguration = new ConfigurationBuilder()
    .AddUserSecrets<OrdersIntegrationTests>()
    .AddEnvironmentVariables()
    .Build();

        var connectionString =
            testConfiguration.GetConnectionString("TestConnection");

        Assert.False(
            string.IsNullOrWhiteSpace(connectionString),
            "TestConnection is missing from the test project's user secrets.");

        // Refuse to run this test against a differently named database.
        var connection = new NpgsqlConnectionStringBuilder(connectionString);

        Assert.Equal("payledger_test", connection.Database);

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");

                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:DefaultConnection"] =
                                connectionString
                        });
                });
            });

        // Start the test host.
        using var client = factory.CreateClient();

        // Create or update tables in the test database using our migrations.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var activeConnection = new NpgsqlConnectionStringBuilder(
                db.Database.GetConnectionString());

            Assert.Equal("payledger_test", activeConnection.Database);

            await db.Database.MigrateAsync();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/orders");
        var idempotencyKey = $"test-{Guid.NewGuid():N}";

        request.Headers.Add("Idempotency-Key", idempotencyKey); 
        request.Content = JsonContent.Create(new
        {
            amountPaise = 1000,
            currency = "INR"
        });

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var secondRequest = new HttpRequestMessage(HttpMethod.Post, "/orders");
    secondRequest.Headers.Add("Idempotency-Key", idempotencyKey);
secondRequest.Content = JsonContent.Create(new
{
        amountPaise = 1000,
    currency = "INR"
});

using var secondResponse = await client.SendAsync(secondRequest);

    Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);

using var firstJson = await System.Text.Json.JsonDocument.ParseAsync(
    await response.Content.ReadAsStreamAsync());

using var secondJson = await System.Text.Json.JsonDocument.ParseAsync(
    await secondResponse.Content.ReadAsStreamAsync());

var firstOrderId = firstJson.RootElement.GetProperty("id").GetGuid();
var secondOrderId = secondJson.RootElement.GetProperty("id").GetGuid();

Assert.Equal(firstOrderId, secondOrderId);

using var verificationScope = factory.Services.CreateScope();
var verificationDb = verificationScope.ServiceProvider
    .GetRequiredService<AppDbContext>();

var orderCount = await verificationDb.Orders
    .CountAsync(order => order.IdempotencyKey == idempotencyKey);

Assert.Equal(1, orderCount);
    }
}