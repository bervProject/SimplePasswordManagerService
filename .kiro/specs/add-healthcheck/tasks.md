# Implementation Plan

- [x] 1. Add the health response writer
  - [x] 1.1 Create `Healths/HealthResponseWriter.cs` with `WriteAsync(HttpContext, HealthReport)`
    - Write JSON with `status` and, per check, `status` and `description`; omit `data` and exception details
    - Set content type to `application/json; charset=utf-8`
    - _Requirements: 4.1, 4.2, 4.4_
  - [x] 1.2 Remove the local `WriteResponse` function from `Program.cs`
    - _Requirements: 4.1_

- [x] 2. Update `MongoHealthCheck`
  - [x] 2.1 Inject `IServiceProvider` and `ILogger<MongoHealthCheck>`, and resolve `ICredentialRepo` from a created scope inside the try block
    - Return `Unhealthy("MongoDB is unavailable")` when `IsHealthy` is false, when resolution fails, or on any exception
    - Log exceptions and do not pass them into the result
    - _Requirements: 2.2, 2.5, 2.6, 4.3, 4.5_

- [x] 3. Wire the endpoints in `Program.cs`
  - [x] 3.1 Register a `self` check tagged `live` and the `mongo` check tagged `ready`
    - _Requirements: 1.2, 2.2_
  - [x] 3.2 Map `/healthz/live`, `/healthz/ready`, and `/healthz` with tag predicates, `HealthResponseWriter.WriteAsync`, and `AllowAnonymous()`
    - `/healthz` uses the readiness options
    - Keep `Program` as `public partial`
    - _Requirements: 1.1, 1.3, 1.4, 2.1, 2.3, 2.4, 3.1, 3.2, 3.3, 5.1, 5.2_

- [x] 4. Checkpoint
  - Run `dotnet build -c Release` and confirm it succeeds. Ask the user if questions arise.

- [x] 5. Add automated tests in `SimplePasswordManagerService.Integration.Tests`
  - [x] 5.1 Write unit tests for `HealthResponseWriter`
    - Verify content type, `status`, check names, and descriptions, and that exception messages are absent
    - _Requirements: 4.1, 4.2, 4.4, 7.4_
  - [x] 5.2 Write unit tests for `MongoHealthCheck`
    - Cover repo returns false, repo throws, and repo cannot be resolved; verify exceptions are logged
    - _Requirements: 2.5, 2.6, 4.3, 4.5_
  - [x] 5.3 Write integration tests for `/healthz/live`
    - Anonymous request returns 200 and `Healthy`, lists only `self`, and returns 200 when the Mongo check is unhealthy
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 3.1, 7.1_
  - [x] 5.4 Write integration tests for `/healthz/ready` and `/healthz`
    - Override `ICredentialRepo` through `WithWebHostBuilder`; verify 200 when healthy and 503 when unhealthy for both routes
    - _Requirements: 2.1, 2.3, 2.4, 3.2, 5.1, 5.2, 7.2, 7.3_
  - [x] 5.5 Write an integration test that a non-health route still requires sign-in
    - _Requirements: 3.3_

- [x] 6. Document the endpoints
  - [x] 6.1 Add a "Health checks" section to `README.md`
    - Cover the three routes, status codes, example response, and a probe example (Docker Compose and Kubernetes)
    - Note that liveness does not depend on MongoDB
    - _Requirements: 6.1, 6.2, 6.3_
  - [x] 6.2 Update the `/healthz` convention line in `AGENTS.md` to mention the new routes
    - _Requirements: 6.1_

- [x] 7. Final checkpoint
  - Run `dotnet test` with MongoDB available and confirm all tests pass. Ask the user if questions arise.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1", "2.1"] },
    { "id": 1, "tasks": ["1.2", "3.1"] },
    { "id": 2, "tasks": ["3.2"] },
    { "id": 3, "tasks": ["4"] },
    { "id": 4, "tasks": ["5.1", "5.2", "5.3", "5.4", "5.5", "6.1", "6.2"] },
    { "id": 5, "tasks": ["7"] }
  ]
}
```
