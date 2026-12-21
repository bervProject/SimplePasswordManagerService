# Design Document

## Overview

The Service already registers `MongoHealthCheck` (check name `mongo`) and maps it at `/healthz` with a custom JSON writer. This design splits that into two tagged check groups, exposes them as `/healthz/live` and `/healthz/ready`, keeps `/healthz` as an alias of readiness, makes all three routes anonymous, and stops the JSON writer from leaking exception details. It also adds tests and README documentation.

Key decisions:

- **Tags instead of separate registrations.** Each check carries a tag (`live` or `ready`). Each endpoint uses `HealthCheckOptions.Predicate` to select by tag. This is the standard ASP.NET Core approach and needs no new packages.
- **`.AllowAnonymous()` on the endpoints.** `app.MapHealthChecks(...)` returns an endpoint convention builder. Calling `AllowAnonymous()` overrides the `FallbackPolicy` for those routes only (Requirements 3.1 to 3.3, 5.2).
- **Default status code mapping.** Healthy returns 200 and Unhealthy returns 503. This is the built-in behavior, so no custom `ResultStatusCodes` are needed (Requirements 2.3, 2.4).
- **Writer moves out of `Program.cs`.** The existing local function `WriteResponse` moves to `Healths/HealthResponseWriter.cs` so it can be unit tested. It keeps the same JSON shape and drops `data` and exception output.
- **Missing connection string.** `IMongoClient` is only registered when `ConnectionStrings:mongo` is set. `MongoHealthCheck` will depend on `IServiceProvider` and resolve `ICredentialRepo` inside a try block. A resolution failure is caught and reported as Unhealthy (Requirement 2.6).
- **No property-based tests.** The behavior is endpoint wiring, configuration, and documentation. Example-based integration tests and unit tests fit better.

## Architecture

```mermaid
flowchart LR
  Probe[Probe client] -->|GET /healthz/live| Live[Liveness endpoint]
  Probe -->|GET /healthz/ready| Ready[Readiness endpoint]
  Probe -->|GET /healthz| Ready
  Live -->|Predicate: tag live| Self[SelfHealthCheck]
  Ready -->|Predicate: tag ready| Mongo[MongoHealthCheck]
  Mongo --> Repo[ICredentialRepo.IsHealthy]
  Repo --> DB[(MongoDB)]
  Live --> Writer[HealthResponseWriter]
  Ready --> Writer
```

Pipeline order in `Program.cs` is unchanged: `UseRouting`, `UseAuthentication`, `UseAuthorization`, then endpoint mapping. Health endpoints are mapped before `MapFallbackToPage`.

## Components and Interfaces

### Registration (`Program.cs`)

```csharp
builder.Services.AddHealthChecks()
  .AddCheck("self", () => HealthCheckResult.Healthy(), tags: new[] { "live" })
  .AddCheck<MongoHealthCheck>("mongo", tags: new[] { "ready" });
```

### Endpoint mapping (`Program.cs`)

```csharp
var readyOptions = new HealthCheckOptions {
  Predicate = r => r.Tags.Contains("ready"),
  ResponseWriter = HealthResponseWriter.WriteAsync
};
app.MapHealthChecks("/healthz/live", new HealthCheckOptions {
  Predicate = r => r.Tags.Contains("live"),
  ResponseWriter = HealthResponseWriter.WriteAsync
}).AllowAnonymous();
app.MapHealthChecks("/healthz/ready", readyOptions).AllowAnonymous();
app.MapHealthChecks("/healthz", readyOptions).AllowAnonymous();
```

### `HealthResponseWriter` (new, `Healths/HealthResponseWriter.cs`)

```csharp
public static class HealthResponseWriter {
  public static Task WriteAsync(HttpContext context, HealthReport report);
}
```

- Sets `Content-Type: application/json; charset=utf-8` (Requirement 4.1).
- Writes `{ "status": "...", "results": { "<name>": { "status": "...", "description": "..." } } }` (Requirement 4.2).
- Never writes `entry.Exception`, `entry.Data`, or exception messages (Requirement 4.4).
- Writes directly to `context.Response.BodyWriter` using `Utf8JsonWriter`, which removes the intermediate memory stream.

### `MongoHealthCheck` (modified)

- Constructor takes `IServiceProvider` and `ILogger<MongoHealthCheck>`.
- `CheckHealthAsync` resolves `ICredentialRepo` from a created scope (the repo is registered as scoped, and the check is transient).
- On any exception, logs it with `LogError` and returns `HealthCheckResult.Unhealthy("MongoDB is unavailable")`. The exception object is not passed into the result, so the report cannot expose it (Requirements 2.5, 4.3, 4.5).
- When `IsHealthy` returns false, it returns `Unhealthy("MongoDB is unavailable")`.
- When healthy, it returns `Healthy("MongoDB is reachable")`.

### Documentation (`README.md`)

A "Health checks" section lists the three routes, status codes, an example response body, and a probe example (Docker Compose `healthcheck` and a Kubernetes snippet). It states that the liveness route does not depend on MongoDB (Requirements 6.1 to 6.3).

## Data Models

Health report JSON:

```json
{
  "status": "Healthy | Degraded | Unhealthy",
  "results": {
    "mongo": { "status": "Unhealthy", "description": "MongoDB is unavailable" }
  }
}
```

No persisted data or new configuration keys are introduced.

## Error Handling

| Condition | Result |
|---|---|
| MongoDB ping fails | `CredentialRepo.IsHealthy` logs and returns false. Readiness returns 503 with `Unhealthy`. |
| `ICredentialRepo` cannot be resolved (no connection string) | `MongoHealthCheck` logs and returns Unhealthy. Readiness returns 503. |
| Unexpected exception in a check | The framework or `MongoHealthCheck` produces Unhealthy. The writer omits the exception. |
| MongoDB down, liveness requested | Only the `self` check runs, so the response is 200. |

## Testing Strategy

Property-based testing does not apply. Tests are example-based. They use xunit, matching the existing test projects.

**Unit tests** (`SimplePasswordManagerService.Business.Tests` cannot reference the web project today, so these go in the Integration test project):

- `HealthResponseWriter` output contains `status`, check names, and descriptions, and omits exception messages (Requirements 4.1 to 4.4, 7.4).
- `MongoHealthCheck` returns Unhealthy when the repo returns false, when it throws, and when it cannot be resolved, and logs on exceptions (Requirements 2.5, 2.6, 4.5).

**Integration tests** (`WebApplicationFactory<Program>` in `SimplePasswordManagerService.Integration.Tests`), with a client that does not follow redirects and sends no credentials:

- `/healthz/live` returns 200 and `Healthy` (Requirements 1.1, 1.3, 3.1, 7.1).
- `/healthz/live` returns 200 when the Mongo check is replaced by an unhealthy one (Requirement 1.4).
- `/healthz/ready` returns 200 with a healthy stub and 503 with an unhealthy stub (Requirements 2.1 to 2.4, 3.2, 7.2, 7.3). The stub is injected by overriding the `ICredentialRepo` registration through `WithWebHostBuilder`, so no MongoDB is needed for these tests.
- `/healthz` behaves like `/healthz/ready` (Requirements 5.1, 5.2).
- A non-health route such as `/` still redirects to sign-in or returns 401, confirming the fallback policy remains (Requirement 3.3).
- Liveness response lists only the `self` check (Requirement 1.2).

**Documentation check:** manual review of the README section against Requirement 6.

## Requirement Coverage

| Requirement | Covered by |
|---|---|
| 1 | Tagged `self` check, `/healthz/live` mapping, integration tests |
| 2 | Tagged `mongo` check, `/healthz/ready` mapping, `MongoHealthCheck` changes |
| 3 | `AllowAnonymous()` on all three routes, fallback policy test |
| 4 | `HealthResponseWriter`, `MongoHealthCheck` logging |
| 5 | `/healthz` mapped with the readiness options |
| 6 | README section |
| 7 | Unit and integration tests above |
