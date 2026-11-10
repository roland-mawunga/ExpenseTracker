using System.Net;
using System.Text.Json;
using DotnetAPI.Database;
using DotnetAPI.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DotnetAPI.Tests;

/// <summary>
/// Forces a real unhandled exception through the full API pipeline and checks that the
/// client gets a generic ProblemDetails 500 with no internals leaked.
/// </summary>
public class ExceptionHandlingTests : IDisposable
{
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private WebApplicationFactory<Program> CreateFactory(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
            {
                // Never touch the real data folder: point startup at the throwaway DB.
                services.RemoveAll<DatabaseSettings>();
                services.AddSingleton(_db.Settings);

                // Transactions read from a DB file in a directory that doesn't exist,
                // so SQLite throws "unable to open database file" on every query.
                var missingDir = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}");
                var broken = DatabaseSettings.Create(Path.Combine(missingDir, "nope.db"), _db.Settings.SchemaPath);
                services.RemoveAll<TransactionRepository>();
                services.AddScoped(_ => new TransactionRepository(broken));
            });
        });

    [Theory]
    [InlineData("Development")]   // the developer exception page must not take over
    [InlineData("Production")]
    public async Task UnhandledException_ReturnsGenericProblemDetails500(string environment)
    {
        using var factory = CreateFactory(environment);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/transactions");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("An unexpected error occurred", root.GetProperty("title").GetString());
        Assert.Equal("An unexpected error occurred while processing the request.", root.GetProperty("detail").GetString());
        Assert.True(root.TryGetProperty("traceId", out _), "traceId should be present for log correlation");

        // No exception type, message, or stack trace in the body.
        Assert.False(root.TryGetProperty("exception", out _));
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SQLite", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unable to open", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", body);
        Assert.DoesNotContain(".cs:line", body);
    }
}
