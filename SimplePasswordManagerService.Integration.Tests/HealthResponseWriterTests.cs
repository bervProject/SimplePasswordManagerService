using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using SimplePasswordManagerService.Healths;

namespace SimplePasswordManagerService.Integration.Tests;

public class HealthResponseWriterTests
{
  private const string SecretMessage = "secret-connection-failure-details";

  private static async Task<(DefaultHttpContext Context, JsonDocument Json, string Raw)> WriteAsync(HealthReport report)
  {
    var context = new DefaultHttpContext();
    context.Response.Body = new MemoryStream();

    await HealthResponseWriter.WriteAsync(context, report);
    await context.Response.BodyWriter.FlushAsync();

    context.Response.Body.Position = 0;
    var raw = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    return (context, JsonDocument.Parse(raw), raw);
  }

  private static HealthReport CreateReport(params (string Name, HealthStatus Status, string? Description, Exception? Exception)[] entries)
  {
    var dict = entries.ToDictionary(
      e => e.Name,
      e => new HealthReportEntry(e.Status, e.Description, TimeSpan.Zero, e.Exception, null));
    return new HealthReport(dict, TimeSpan.Zero);
  }

  [Fact]
  public async Task WriteAsync_SetsJsonContentType()
  {
    var report = CreateReport(("self", HealthStatus.Healthy, "ok", null));

    var (context, _, _) = await WriteAsync(report);

    Assert.Equal("application/json; charset=utf-8", context.Response.ContentType);
  }

  [Theory]
  [InlineData(HealthStatus.Healthy, "Healthy")]
  [InlineData(HealthStatus.Degraded, "Degraded")]
  [InlineData(HealthStatus.Unhealthy, "Unhealthy")]
  public async Task WriteAsync_WritesOverallStatus(HealthStatus status, string expected)
  {
    var report = CreateReport(("mongo", status, "desc", null));

    var (_, json, _) = await WriteAsync(report);

    Assert.Equal(expected, json.RootElement.GetProperty("status").GetString());
  }

  [Fact]
  public async Task WriteAsync_WritesCheckNamesStatusesAndDescriptions()
  {
    var report = CreateReport(
      ("self", HealthStatus.Healthy, "self is fine", null),
      ("mongo", HealthStatus.Unhealthy, "MongoDB is unavailable", null));

    var (_, json, _) = await WriteAsync(report);

    var results = json.RootElement.GetProperty("results");
    Assert.Equal(2, results.EnumerateObject().Count());
    Assert.Equal("Healthy", results.GetProperty("self").GetProperty("status").GetString());
    Assert.Equal("self is fine", results.GetProperty("self").GetProperty("description").GetString());
    Assert.Equal("Unhealthy", results.GetProperty("mongo").GetProperty("status").GetString());
    Assert.Equal("MongoDB is unavailable", results.GetProperty("mongo").GetProperty("description").GetString());
  }

  [Fact]
  public async Task WriteAsync_DoesNotExposeExceptionDetails()
  {
    var exception = new InvalidOperationException(SecretMessage);
    var report = CreateReport(("mongo", HealthStatus.Unhealthy, "MongoDB is unavailable", exception));

    var (_, json, raw) = await WriteAsync(report);

    Assert.DoesNotContain(SecretMessage, raw);
    Assert.DoesNotContain(nameof(InvalidOperationException), raw);
    var entry = json.RootElement.GetProperty("results").GetProperty("mongo");
    Assert.False(entry.TryGetProperty("exception", out _));
    Assert.False(entry.TryGetProperty("data", out _));
  }
}
