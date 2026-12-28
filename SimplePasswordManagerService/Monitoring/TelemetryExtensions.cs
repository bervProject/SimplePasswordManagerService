using OpenTelemetry;
using SimplePasswordManagerService.Business.Monitoring;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace SimplePasswordManagerService.Monitoring;

public static class TelemetryExtensions
{
  public const string DefaultServiceName = "spms";
  private const string MongoActivitySourceName = "MongoDB.Driver";
  private const string EndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";
  private const string ServiceNameVariable = "OTEL_SERVICE_NAME";

  /// <summary>
  /// Registers OpenTelemetry traces, metrics and logs. The OTLP exporter is added only
  /// when OTEL_EXPORTER_OTLP_ENDPOINT is set. Without it, nothing is exported.
  /// </summary>
  public static IServiceCollection AddSpmsTelemetry(this IServiceCollection services, IConfiguration config)
  {
    var serviceName = config[ServiceNameVariable];
    if (string.IsNullOrWhiteSpace(serviceName))
    {
      serviceName = DefaultServiceName;
    }

    var otel = services.AddOpenTelemetry()
      .ConfigureResource(r => r.AddService(serviceName))
      .WithTracing(t => t
        .AddAspNetCoreInstrumentation(o =>
          o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/healthz"))
        .AddHttpClientInstrumentation()
        // MongoDB.Driver 3.x emits spans natively from this ActivitySource.
        .AddSource(MongoActivitySourceName))
      .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddMeter(SpmsMetrics.MeterName))
      .WithLogging();

    if (!string.IsNullOrWhiteSpace(config[EndpointVariable]))
    {
      otel.UseOtlpExporter();
    }

    return services;
  }
}
