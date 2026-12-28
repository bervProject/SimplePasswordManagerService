using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SimplePasswordManagerService.Business.Monitoring;
namespace SimplePasswordManagerService.Integration.Tests;

/// <summary>
/// Marks a test that needs a reachable MongoDB. The test is reported as skipped, with the reason, when none answers.
/// </summary>
public sealed class FactRequiresMongoAttribute : FactAttribute
{
  public FactRequiresMongoAttribute()
  {
    var unavailable = MongoProbe.UnavailableReason;
    if (unavailable != null)
    {
      Skip = unavailable;
    }
  }
}

internal static class MongoProbe
{
  public static string ConnectionString { get; } =
    Environment.GetEnvironmentVariable("ConnectionStrings__mongo") ?? "mongodb://localhost:27017";

  public static string? UnavailableReason { get; } = Probe();

  private static string? Probe()
  {
    try
    {
      var settings = MongoClientSettings.FromConnectionString(ConnectionString);
      settings.ServerSelectionTimeout = TimeSpan.FromSeconds(2);
      settings.ConnectTimeout = TimeSpan.FromSeconds(2);
      new MongoClient(settings).GetDatabase("admin").RunCommand<BsonDocument>(new BsonDocument("ping", 1));
      return null;
    }
    catch (Exception ex)
    {
      return $"MongoDB is not reachable at {ConnectionString} ({ex.GetType().Name}). Start MongoDB to run this test.";
    }
  }
}

/// <summary>
/// Telemetry tests. Each host exports to in-memory exporters. ActivitySources and Meters are process-wide, so a host can
/// also see spans from other hosts running in parallel. Assertions therefore match on unique paths, tags, or names.
/// </summary>
public class TelemetryTests : IDisposable
{
  private readonly List<WebApplicationFactory<Program>> _factories = new();

  public void Dispose()
  {
    foreach (var factory in _factories)
    {
      factory.Dispose();
    }
  }

  private sealed record Captured(
    ConcurrentQueue<Activity> Spans,
    ConcurrentQueue<Metric> Metrics,
    ConcurrentQueue<LogRecord> Logs,
    WebApplicationFactory<Program> Factory);

  private Captured CreateHost(params (string Key, string Value)[] settings)
  {
    var spans = new ConcurrentQueue<Activity>();
    var metrics = new ConcurrentQueue<Metric>();
    var logs = new ConcurrentQueue<LogRecord>();
    // Collections passed to AddInMemoryExporter are ICollection<T>. Use thread-safe wrappers.
    var spanList = new SynchronizedList<Activity>(spans);
    var metricList = new SynchronizedList<Metric>(metrics);
    var logList = new SynchronizedList<LogRecord>(logs);

    var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
      builder.UseSetting("EncryptSettings:SecretKey", "telemetry-test-key");
      builder.UseSetting("AzureAd:ClientId", "dummy");
      builder.UseSetting("AzureAd:ClientSecret", "dummy");
      foreach (var (key, value) in settings)
      {
        builder.UseSetting(key, value);
      }
      builder.ConfigureServices(services =>
      {
        services.ConfigureOpenTelemetryTracerProvider((_, b) => b.AddInMemoryExporter(spanList));
        services.ConfigureOpenTelemetryMeterProvider((_, b) => b.AddInMemoryExporter(metricList));
        services.ConfigureOpenTelemetryLoggerProvider((_, b) => b.AddInMemoryExporter(logList));
      });
    });
    _factories.Add(factory);
    return new Captured(spans, metrics, logs, factory);
  }

  private static void Flush(Captured host)
  {
    var sp = host.Factory.Services;
    sp.GetRequiredService<TracerProvider>().ForceFlush(10_000);
    sp.GetRequiredService<MeterProvider>().ForceFlush(10_000);
    sp.GetRequiredService<LoggerProvider>().ForceFlush(10_000);
  }

  private static HttpClient CreateClient(Captured host) =>
    host.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

  private static string? Tag(Activity a, string key) => a.GetTagItem(key)?.ToString();

  // Validates: Requirement 8.1
  [Fact]
  public async Task Request_RecordsServerSpan()
  {
    var host = CreateHost();
    var path = $"/telemetry-probe-{Guid.NewGuid():N}";

    // The response status is irrelevant (anonymous requests are challenged). Only the span matters.
    using var response = await CreateClient(host).GetAsync(path);
    Flush(host);

    var span = Assert.Single(host.Spans, a => a.Kind == ActivityKind.Server && Tag(a, "url.path") == path);
    Assert.Equal("Microsoft.AspNetCore", span.Source.Name);
  }

  // Validates: Requirement 8.4
  [Theory]
  [InlineData("/healthz/live")]
  [InlineData("/healthz/ready")]
  [InlineData("/healthz")]
  public async Task HealthRequest_RecordsNoSpan(string healthPath)
  {
    var host = CreateHost();
    var control = $"/telemetry-probe-{Guid.NewGuid():N}";
    var client = CreateClient(host);

    // /healthz/ready needs MongoDB and may answer 503 or 500. The status does not matter here.
    using var health = await client.GetAsync(healthPath);
    using var other = await client.GetAsync(control);
    Flush(host);

    // The control request proves server spans are being recorded at all, so an empty health result is meaningful.
    Assert.Contains(host.Spans, a => a.Kind == ActivityKind.Server && Tag(a, "url.path") == control);
    Assert.DoesNotContain(host.Spans, a => Tag(a, "url.path")?.StartsWith("/healthz", StringComparison.Ordinal) == true);
  }

  // Validates: Requirements 8.3, 9.1
  [Fact]
  public async Task OutgoingHttpRequest_RecordsClientSpanAndHttpClientMetric()
  {
    var host = CreateHost();
    _ = host.Factory.Services; // start the host so the tracer and meter providers are built
    using var server = new TinyHttpServer();

    using var http = new HttpClient();
    using var response = await http.GetAsync($"{server.BaseUrl}/client-probe");
    Flush(host);

    Assert.Contains(host.Spans, a =>
      a.Kind == ActivityKind.Client && Tag(a, "url.full")?.EndsWith("/client-probe", StringComparison.Ordinal) == true);
    Assert.Contains(host.Metrics, m => m.Name == "http.client.request.duration");
  }

  // Validates: Requirement 8.2. The driver emits spans natively, so this needs a reachable MongoDB.
  [FactRequiresMongo]
  public void MongoOperation_RecordsMongoSpan()
  {
    var host = CreateHost(("ConnectionStrings:mongo", MongoProbe.ConnectionString));
    var client = host.Factory.Services.GetRequiredService<IMongoClient>();

    // Read-only operation on a scratch collection. It does not touch spms.credentials.
    client.GetDatabase("spms_telemetry_probe").GetCollection<BsonDocument>("probe").CountDocuments(FilterDefinition<BsonDocument>.Empty);
    Flush(host);

    Assert.Contains(host.Spans, a => a.Source.Name == "MongoDB.Driver" && Tag(a, "db.system.name") == "mongodb");
  }

  // Validates: Requirement 8.2 (source name). Does not need a server: the name comes from the driver itself.
  [Fact]
  public void MongoActivitySourceName_MatchesDriverConstant()
  {
    // Docs (MongoDB .NET/C# Driver 3.7+, "Trace Operations with OpenTelemetry"): the driver emits on an
    // ActivitySource named MongoDB.Driver, exposed as MongoTelemetry.ActivitySourceName.
    Assert.Equal("MongoDB.Driver", MongoTelemetry.ActivitySourceName);
  }

  // Validates: Requirement 10.3
  [Fact]
  public void NoServiceNameSetting_UsesSpmsServiceName()
  {
    var host = CreateHost();

    var resource = host.Factory.Services.GetRequiredService<TracerProvider>().GetResource();

    Assert.Equal("spms", ServiceName(resource));
  }

  // Validates: Requirement 10.3 (the default applies only when OTEL_SERVICE_NAME is not set)
  [Fact]
  public void ServiceNameSetting_OverridesDefault()
  {
    var host = CreateHost(("OTEL_SERVICE_NAME", "spms-custom"));

    var resource = host.Factory.Services.GetRequiredService<TracerProvider>().GetResource();

    Assert.Equal("spms-custom", ServiceName(resource));
  }

  private static string? ServiceName(Resource resource) =>
    resource.Attributes.FirstOrDefault(kv => kv.Key == "service.name").Value?.ToString();

  // Validates: Requirement 10.5
  [Fact]
  public void ILoggerOutput_ReachesOpenTelemetryLogPipeline()
  {
    var host = CreateHost();
    var marker = $"telemetry-log-probe-{Guid.NewGuid():N}";

    host.Factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TelemetryTests").LogWarning("{Marker}", marker);
    Flush(host);

    Assert.Contains(host.Logs, r => r.Body == "{Marker}" && r.Attributes?.Any(kv => Equals(kv.Value, marker)) == true);
  }

  // Validates: Requirements 9.1, 9.5
  [Fact]
  public async Task MetersAreRegistered_AspNetCoreRuntimeAndBusinessMetrics()
  {
    var host = CreateHost();
    var provider = $"telemetry-test-{Guid.NewGuid():N}";

    using var response = await CreateClient(host).GetAsync($"/telemetry-probe-{Guid.NewGuid():N}");
    SpmsMetrics.RecordSecretProviderFailure(provider);
    Flush(host);

    Assert.Contains(host.Metrics, m => m.Name == "http.server.request.duration");
    Assert.Contains(host.Metrics, m => m.Name.StartsWith("dotnet.", StringComparison.Ordinal));
    var failures = host.Metrics.Where(m => m.Name == "secret_provider_failures" && m.MeterName == SpmsMetrics.MeterName).ToList();
    Assert.NotEmpty(failures);
    Assert.Contains(failures, m => HasProviderPoint(m, provider));
  }

  private static bool HasProviderPoint(Metric metric, string provider)
  {
    foreach (var point in metric.GetMetricPoints())
    {
      foreach (var tag in point.Tags)
      {
        if (tag.Key == "provider" && Equals(tag.Value, provider) && point.GetSumLong() >= 1)
        {
          return true;
        }
      }
    }
    return false;
  }

  // Validates: Requirement 10.2. A local receiver stands in for a collector. With no endpoint set, nothing connects.
  [Fact]
  public async Task NoOtlpEndpoint_ExportsNothing()
  {
    using var receiver = new TinyHttpServer();
    var host = CreateHost(); // the receiver address is deliberately NOT passed to the app

    using var response = await CreateClient(host).GetAsync($"/telemetry-probe-{Guid.NewGuid():N}");
    Flush(host);

    Assert.Empty(receiver.RequestPaths);
    // Sanity check on the test itself: the in-memory exporters did receive data, so the pipeline was active.
    Assert.NotEmpty(host.Spans);
  }

  // Validates: Requirement 10.1
  [Fact]
  public async Task OtlpEndpointSet_ExportsTracesMetricsAndLogs()
  {
    using var receiver = new TinyHttpServer();
    var host = CreateHost(
      ("OTEL_EXPORTER_OTLP_ENDPOINT", receiver.BaseUrl),
      ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"));

    using var response = await CreateClient(host).GetAsync($"/telemetry-probe-{Guid.NewGuid():N}");
    host.Factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TelemetryTests").LogWarning("otlp probe");
    SpmsMetrics.RecordSecretProviderFailure("telemetry-otlp-probe");
    Flush(host);

    var paths = receiver.RequestPaths.ToList();
    Assert.Contains("/v1/traces", paths);
    Assert.Contains("/v1/metrics", paths);
    Assert.Contains("/v1/logs", paths);
  }

  // Validates: Requirement 10.4
  [Fact]
  public async Task UnreachableOtlpEndpoint_AppKeepsServing()
  {
    // Reserve a free port, then close it so nothing listens there.
    var probe = new TcpListener(IPAddress.Loopback, 0);
    probe.Start();
    var port = ((IPEndPoint)probe.LocalEndpoint).Port;
    probe.Stop();
    var host = CreateHost(
      ("OTEL_EXPORTER_OTLP_ENDPOINT", $"http://127.0.0.1:{port}"),
      ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"));
    var client = CreateClient(host);

    using var first = await client.GetAsync("/healthz/live");
    Flush(host); // export fails. This must neither throw nor stop the host.
    using var second = await client.GetAsync("/healthz/live");
    using var third = await client.GetAsync($"/telemetry-probe-{Guid.NewGuid():N}");

    Assert.Equal(HttpStatusCode.OK, first.StatusCode);
    Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    Assert.NotEqual(HttpStatusCode.ServiceUnavailable, third.StatusCode);
  }

  /// <summary>Minimal loopback HTTP server. Records request paths and answers 200 with an empty body.</summary>
  private sealed class TinyHttpServer : IDisposable
  {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<string> _paths = new();

    public TinyHttpServer()
    {
      _listener.Start();
      _ = Task.Run(AcceptLoop);
    }

    public string BaseUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public IEnumerable<string> RequestPaths => _paths.ToArray();

    private async Task AcceptLoop()
    {
      while (!_cts.IsCancellationRequested)
      {
        TcpClient client;
        try
        {
          client = await _listener.AcceptTcpClientAsync(_cts.Token);
        }
        catch
        {
          return;
        }
        _ = Task.Run(() => Handle(client));
      }
    }

    private async Task Handle(TcpClient client)
    {
      using (client)
      {
        try
        {
          var stream = client.GetStream();
          var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
          while (!_cts.IsCancellationRequested)
          {
            var requestLine = await reader.ReadLineAsync(_cts.Token);
            if (requestLine == null)
            {
              return;
            }
            var parts = requestLine.Split(' ');
            var contentLength = 0;
            string? header;
            while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync(_cts.Token)))
            {
              if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
              {
                contentLength = int.Parse(header["Content-Length:".Length..].Trim());
              }
            }
            var buffer = new char[contentLength];
            var read = 0;
            while (read < contentLength)
            {
              var n = await reader.ReadAsync(buffer.AsMemory(read), _cts.Token);
              if (n == 0)
              {
                break;
              }
              read += n;
            }
            if (parts.Length > 1)
            {
              _paths.Enqueue(parts[1]);
            }
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nContent-Type: application/x-protobuf\r\n\r\n");
            await stream.WriteAsync(response, _cts.Token);
          }
        }
        catch
        {
          // Connection closed by the client. Nothing to do.
        }
      }
    }

    public void Dispose()
    {
      _cts.Cancel();
      _listener.Stop();
      _cts.Dispose();
    }
  }

  /// <summary>Thread-safe ICollection adapter over a ConcurrentQueue, for the in-memory exporters.</summary>
  private sealed class SynchronizedList<T> : ICollection<T>
  {
    private readonly ConcurrentQueue<T> _queue;

    public SynchronizedList(ConcurrentQueue<T> queue)
    {
      _queue = queue;
    }

    public int Count => _queue.Count;
    public bool IsReadOnly => false;
    public void Add(T item) => _queue.Enqueue(item);
    public void Clear() => _queue.Clear();
    public bool Contains(T item) => _queue.Contains(item);
    public void CopyTo(T[] array, int arrayIndex) => _queue.ToArray().CopyTo(array, arrayIndex);
    public bool Remove(T item) => throw new NotSupportedException();
    public IEnumerator<T> GetEnumerator() => _queue.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
  }
}
