# Monitoring

SPMS exposes health endpoints for probes and exports OpenTelemetry traces, metrics, and logs over OTLP. Export is off unless you set an endpoint.

## Health endpoints

`/healthz/live`, `/healthz/ready`, and `/healthz` are anonymous. Status codes, response format, and Docker Compose and Kubernetes probe examples are in the [Health checks section of the README](../README.md#health-checks).

Requests whose path starts with `/healthz` are excluded from traces, so probes do not add noise.

## Signals

| Signal | Sources |
|---|---|
| Traces | ASP.NET Core server spans, `HttpClient` client spans, and MongoDB driver spans (`MongoDB.Driver` activity source). `/healthz*` requests are excluded. |
| Metrics | ASP.NET Core, `HttpClient`, and .NET runtime metrics, plus the `SimplePasswordManagerService` meter (business counters below). |
| Logs | Application logs written through `ILogger`, sent to the OpenTelemetry log pipeline. |

Telemetry never contains secret keys, vault tokens, emails, passwords, or ciphertext. Business counters are not tagged with user ID, email, or site URL.

## OpenTelemetry environment variables

The code in `SimplePasswordManagerService/Monitoring/TelemetryExtensions.cs` reads two variables itself. The OTLP exporter then reads the standard OpenTelemetry exporter variables.

| Variable | Required | Secret | Effect |
|---|---|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | No | No | When set, traces, metrics, and logs are exported to this OTLP endpoint. When unset, nothing is exported. Example: `http://otel-collector:4317`. |
| `OTEL_SERVICE_NAME` | No | No | Service name on all signals. Defaults to `spms`. |
| `OTEL_EXPORTER_OTLP_HEADERS` | No | Yes | Headers sent to the backend, for example `api-key=<your-key>`. Set it from your secret store, never commit it. |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | No | No | `grpc` or `http/protobuf`. Handled by the OpenTelemetry .NET exporter, so its default applies when unset. |
| `OTEL_EXPORTER_OTLP_TIMEOUT` | No | No | Export timeout in milliseconds. Handled by the OpenTelemetry .NET exporter. |

Only `OTEL_EXPORTER_OTLP_ENDPOINT` turns export on. If the endpoint is unreachable, SPMS keeps serving requests and the exporter drops data.

## Business metrics

The meter name is `SimplePasswordManagerService`.

| Counter | Incremented when | Tags |
|---|---|---|
| `credentials_created` | A credential is created. | None |
| `credentials_read` | A credential is read. | None |
| `credentials_deleted` | A credential is deleted. | None |
| `secret_provider_failures` | A secret provider fails to return the secret key. | `provider`: the value of `SecretProvider:Provider` |

## Example: OpenTelemetry Collector

Run SPMS with the endpoint pointing at a collector:

```yaml
# docker-compose.override.yml (excerpt)
services:
  spms:
    environment:
      OTEL_EXPORTER_OTLP_ENDPOINT: http://otel-collector:4317
      OTEL_SERVICE_NAME: spms
  otel-collector:
    image: otel/opentelemetry-collector-contrib:latest
    command: ["--config=/etc/otelcol/config.yaml"]
    volumes:
      - ./otel-collector.yaml:/etc/otelcol/config.yaml:ro
```

A minimal collector config that receives OTLP and prints it to the collector log (replace the `debug` exporter with your backend's exporter):

```yaml
# otel-collector.yaml
receivers:
  otlp:
    protocols:
      grpc:
        endpoint: 0.0.0.0:4317
      http:
        endpoint: 0.0.0.0:4318

processors:
  batch: {}

exporters:
  debug:
    verbosity: basic
  # Example backend. Read the token from the environment, do not hard-code it.
  # otlphttp:
  #   endpoint: https://otlp.example.com
  #   headers:
  #     api-key: ${env:BACKEND_API_KEY}

service:
  pipelines:
    traces:
      receivers: [otlp]
      processors: [batch]
      exporters: [debug]
    metrics:
      receivers: [otlp]
      processors: [batch]
      exporters: [debug]
    logs:
      receivers: [otlp]
      processors: [batch]
      exporters: [debug]
```

To confirm the setup, start the stack, open any SPMS page, and check the collector log for spans from service `spms` and for the `credentials_*` counters after you create, read, or delete a credential.
