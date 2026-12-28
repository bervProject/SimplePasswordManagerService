# Simple Password Manager Service

[![SPMS Build (.NET)](https://github.com/bervProject/SimplePasswordManagerService/actions/workflows/spms-dotnet.yml/badge.svg)](https://github.com/bervProject/SimplePasswordManagerService/actions/workflows/spms-dotnet.yml)
[![codecov](https://codecov.io/github/bervProject/SimplePasswordManagerService/branch/main/graph/badge.svg?token=3y903WRHIN)](https://codecov.io/github/bervProject/SimplePasswordManagerService)
[![Codacy Badge](https://app.codacy.com/project/badge/Grade/5a145d5673b345878291690d9267c36f)](https://www.codacy.com/gh/bervProject/SimplePasswordManagerService/dashboard?utm_source=github.com&amp;utm_medium=referral&amp;utm_content=bervProject/SimplePasswordManagerService&amp;utm_campaign=Badge_Grade)

Simple Password Manager Service

## Tools

.NET

## Storage and encryption key
Credentials are stored in MongoDB. The key that encrypts them comes from a secret key provider: Configuration (default), Azure Key Vault, AWS Secrets Manager, or HashiCorp Vault.

See [docs/secret-providers.md](docs/secret-providers.md) for how to select and configure a provider.

## Documentation

| Document | Contents |
|---|---|
| [docs/configuration.md](docs/configuration.md) | Configuration keys and environment variables. |
| [docs/architecture.md](docs/architecture.md) | How the application is structured. |
| [docs/monitoring.md](docs/monitoring.md) | Logging, metrics, and monitoring integrations. |
| [docs/secret-providers.md](docs/secret-providers.md) | Encryption key providers: Configuration, Azure Key Vault, AWS Secrets Manager, HashiCorp Vault. |
| [docs/deployment.md](docs/deployment.md) | Deploying the service. |

Health endpoints are described in [Health checks](#health-checks) below.

## Health checks

The service exposes three health endpoints. They allow anonymous access, so probes do not need to sign in. All other routes still require authentication.

| Route | Purpose | Checks evaluated |
|---|---|---|
| `/healthz/live` | Liveness: the process is running and can answer requests. | `self` |
| `/healthz/ready` | Readiness: the service can reach MongoDB and can take traffic. | `mongo` |
| `/healthz` | Alias of `/healthz/ready`, kept for existing probes. | `mongo` |

Liveness does not depend on MongoDB. If MongoDB is down, `/healthz/live` still returns `200`, so an orchestrator does not restart a container that only lost its database. Use `/healthz/ready` to stop routing traffic to an instance that cannot reach MongoDB.

### Status codes

| Status | Meaning |
|---|---|
| `200` | The report `status` is `Healthy`. |
| `503` | The report `status` is `Unhealthy`. For readiness this includes a missing `ConnectionStrings:mongo` setting. |

### Response format

Responses use `Content-Type: application/json`. The body has an overall `status` and a `results` object with the `status` and `description` of each evaluated check. Reports never include connection strings, exception messages, or stack traces. Failures are logged by the service instead.

`GET /healthz/ready` while MongoDB is reachable (`200`):

```json
{
  "status": "Healthy",
  "results": {
    "mongo": { "status": "Healthy", "description": "MongoDB is reachable" }
  }
}
```

`GET /healthz/ready` while MongoDB is unreachable (`503`):

```json
{
  "status": "Unhealthy",
  "results": {
    "mongo": { "status": "Unhealthy", "description": "MongoDB is unavailable" }
  }
}
```

`GET /healthz/live` (`200`):

```json
{
  "status": "Healthy",
  "results": {
    "self": { "status": "Healthy", "description": null }
  }
}
```

### Probe examples

Docker Compose. The runtime image (`mcr.microsoft.com/dotnet/aspnet:10.0-preview-alpine`) does not include `curl`, but Alpine's BusyBox provides `wget`, so the example uses `wget`. This assumes you keep the Alpine base image. If you switch to a Debian-based image, install `curl` or `wget` first. The container listens on port `8080`.

```yaml
services:
  backend:
    healthcheck:
      test: ["CMD", "wget", "-q", "-O", "/dev/null", "http://localhost:8080/healthz/live"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 15s
```

Kubernetes:

```yaml
containers:
  - name: spms
    image: spms:latest
    ports:
      - containerPort: 8080
    livenessProbe:
      httpGet:
        path: /healthz/live
        port: 8080
      initialDelaySeconds: 10
      periodSeconds: 30
      timeoutSeconds: 5
    readinessProbe:
      httpGet:
        path: /healthz/ready
        port: 8080
      initialDelaySeconds: 10
      periodSeconds: 10
      timeoutSeconds: 5
```

## Pipelines

### Azure DevOps

```mermaid
flowchart TD
    A[Install AWS CDK CLI] --> B(CDK Synth)
    B --> C[Docker Build]
    C --> D{Is Running in Main?}
    D -->|Yes| E[Push to ECR]
    D -->|No| F[End]
    E --> G[CDK Deploy]
    G --> F
```

## LICENSE

MIT
