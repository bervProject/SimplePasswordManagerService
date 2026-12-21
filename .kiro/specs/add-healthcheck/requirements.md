# Requirements Document

## Introduction

GitHub issue #1182 "Add Healthcheck" asks for health checks covering Databases and Endpoints. The SimplePasswordManagerService web application already registers a MongoDB health check and maps it at `/healthz`. That route currently falls under the application's fallback authorization policy, so orchestrators and load balancers cannot probe it without signing in. There is also no separate liveness probe and no documentation. This feature splits health reporting into liveness and readiness endpoints, makes them reachable anonymously, and documents them.

## Glossary

- **Service**: The SimplePasswordManagerService ASP.NET Core web application.
- **Health_Endpoint**: An HTTP route exposed by the Service that reports health status.
- **Liveness_Endpoint**: The Health_Endpoint at `/healthz/live`, which reports whether the Service process can respond to requests.
- **Readiness_Endpoint**: The Health_Endpoint at `/healthz/ready`, which reports whether the Service and its dependencies can handle traffic.
- **Mongo_Check**: The registered health check named `mongo`, which verifies MongoDB connectivity through `ICredentialRepo.IsHealthy`.
- **Self_Check**: A health check named `self` that has no external dependencies and always reports Healthy while the Service is running.
- **Health_Report**: The JSON response body written by a Health_Endpoint, containing an overall `status` and per-check `results`.
- **Fallback_Policy**: The ASP.NET Core authorization policy that requires authenticated users for all routes without explicit metadata.
- **Probe_Client**: An orchestrator, load balancer, or monitoring tool that calls a Health_Endpoint without credentials.
- **README**: The `README.md` file at the repository root.

## Requirements

### Requirement 1: Liveness endpoint

**User Story:** As an operator, I want a liveness endpoint, so that my orchestrator can tell whether the Service process is running.

#### Acceptance Criteria

1. THE Service SHALL expose the Liveness_Endpoint at `/healthz/live`.
2. THE Service SHALL register the Self_Check as the only health check evaluated by the Liveness_Endpoint.
3. WHEN a Probe_Client requests the Liveness_Endpoint, THE Service SHALL respond with HTTP status 200 and a Health_Report whose `status` is `Healthy`.
4. WHILE MongoDB is unreachable, THE Liveness_Endpoint SHALL respond with HTTP status 200.

### Requirement 2: Readiness endpoint

**User Story:** As an operator, I want a readiness endpoint that checks the database, so that traffic is only sent to instances that can reach MongoDB.

#### Acceptance Criteria

1. THE Service SHALL expose the Readiness_Endpoint at `/healthz/ready`.
2. THE Service SHALL evaluate the Mongo_Check for the Readiness_Endpoint.
3. WHEN a Probe_Client requests the Readiness_Endpoint and the Mongo_Check reports Healthy, THE Service SHALL respond with HTTP status 200 and a Health_Report whose `status` is `Healthy`.
4. IF the Mongo_Check reports Unhealthy, THEN THE Service SHALL respond to the Readiness_Endpoint with HTTP status 503 and a Health_Report whose `status` is `Unhealthy`.
5. IF the Mongo_Check throws an exception, THEN THE Service SHALL report the Mongo_Check as Unhealthy.
6. IF no MongoDB connection string is configured, THEN THE Service SHALL respond to the Readiness_Endpoint with HTTP status 503 instead of failing with an unhandled exception.

### Requirement 3: Anonymous access

**User Story:** As an operator, I want health endpoints to be reachable without signing in, so that automated probes work.

#### Acceptance Criteria

1. THE Service SHALL allow anonymous access to the Liveness_Endpoint.
2. THE Service SHALL allow anonymous access to the Readiness_Endpoint.
3. THE Service SHALL continue to apply the Fallback_Policy to all routes other than the Liveness_Endpoint and the Readiness_Endpoint.

### Requirement 4: Safe and informative reports

**User Story:** As an operator, I want the health report to be informative and safe, so that I can diagnose failures without leaking secrets.

#### Acceptance Criteria

1. THE Service SHALL write each Health_Report as JSON with content type `application/json`.
2. THE Service SHALL include in each Health_Report the `status` and, for every evaluated check, its name, `status`, and `description`.
3. IF a health check reports Unhealthy due to an exception, THEN THE Service SHALL include a generic failure description in the Health_Report.
4. THE Service SHALL exclude connection strings, exception messages, and stack traces from every Health_Report.
5. IF the Mongo_Check catches an exception, THEN THE Service SHALL log the exception.

### Requirement 5: Backward-compatible route

**User Story:** As an existing consumer of `/healthz`, I want the old route to keep working, so that current probes are not broken.

#### Acceptance Criteria

1. THE Service SHALL expose `/healthz` as an alias of the Readiness_Endpoint.
2. THE Service SHALL allow anonymous access to `/healthz`.

### Requirement 6: Documentation

**User Story:** As a contributor, I want the health endpoints documented, so that I can configure probes correctly.

#### Acceptance Criteria

1. THE README SHALL describe the Liveness_Endpoint, the Readiness_Endpoint, and the `/healthz` alias.
2. THE README SHALL describe the HTTP status codes and Health_Report format returned by each Health_Endpoint.
3. THE README SHALL include an example probe configuration that uses the Liveness_Endpoint and the Readiness_Endpoint.

### Requirement 7: Automated tests

**User Story:** As a maintainer, I want automated tests for the health endpoints, so that regressions are caught in CI.

#### Acceptance Criteria

1. THE Service SHALL have automated tests that verify the Liveness_Endpoint returns HTTP status 200 without authentication.
2. THE Service SHALL have automated tests that verify the Readiness_Endpoint returns HTTP status 200 when the Mongo_Check is Healthy.
3. THE Service SHALL have automated tests that verify the Readiness_Endpoint returns HTTP status 503 when the Mongo_Check is Unhealthy.
4. THE Service SHALL have automated tests that verify the Health_Report contains no exception messages.
