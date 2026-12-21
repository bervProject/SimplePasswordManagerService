namespace SimplePasswordManagerService.Healths;

using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public static class HealthResponseWriter
{
  public static Task WriteAsync(HttpContext context, HealthReport report)
  {
    context.Response.ContentType = "application/json; charset=utf-8";

    using var writer = new Utf8JsonWriter(
      context.Response.BodyWriter,
      new JsonWriterOptions { Indented = true });

    writer.WriteStartObject();
    writer.WriteString("status", report.Status.ToString());
    writer.WriteStartObject("results");
    foreach (var entry in report.Entries)
    {
      writer.WriteStartObject(entry.Key);
      writer.WriteString("status", entry.Value.Status.ToString());
      writer.WriteString("description", entry.Value.Description);
      writer.WriteEndObject();
    }
    writer.WriteEndObject();
    writer.WriteEndObject();
    writer.Flush();

    return Task.CompletedTask;
  }
}
