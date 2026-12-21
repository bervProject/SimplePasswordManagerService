# AGENTS.md

Simple Password Manager Service (SPMS): a Blazor Server app on .NET 10 that stores per-user encrypted credentials in MongoDB. Sign-in uses Microsoft Entra ID (Microsoft.Identity.Web).

## Layout

| Project | Purpose |
|---|---|
| `SimplePasswordManagerService/` | Web app. `Program.cs` (minimal hosting), Razor components in `Pages/` and `Shared/`, `Healths/MongoHealthCheck.cs`. |
| `SimplePasswordManagerService.Business/` | Domain code: `Models/`, `Repositories/` (`ICredentialRepo`, `CredentialRepo`), `Utils/CryptoManager.cs`. |
| `SimplePasswordManagerService.Business.Tests/` | Unit tests (for example `CryptoManagerTest`). |
| `SimplePasswordManagerService.Integration.Tests/` | Tests using `WebApplicationFactory<Program>` against a real MongoDB. |
| `SimplePasswordManagerService.Infra/` | AWS CDK (C#) stacks for ECR and deployment. `cdk.out/` is generated output. |

Solution file: `SimplePasswordManagerService.sln`.

## Commands

```powershell
dotnet restore
dotnet build -c Release
dotnet test
docker compose up --build      # app on http://localhost:8085, with MongoDB
```

Integration tests need MongoDB at `mongodb://localhost:27017` and these environment variables (the CI values are shown):

```
ConnectionStrings__mongo=mongodb://localhost:27017
AzureAd__ClientId=dummy
AzureAd__ClientSecret=dummy
```

The integration tests call `DeleteMany` on the `spms.credentials` collection, so never point them at a database with real data.

## Conventions

- Indentation is 2 spaces in C#. Follow `.editorconfig`.
- Nullable reference types are on. Keep repository methods scoped by `userId`, so one user cannot read another user's credentials.
- `Program` is declared `public partial` so tests can use `WebApplicationFactory<Program>`. Keep it that way.
- Configuration comes from `ConnectionStrings:mongo`, `EncryptSettings`, and `AzureAd`. Use environment variables with `__` as the separator, not committed values.
- Never log or commit secrets, plaintext credentials, or encryption keys.
- Health endpoints are anonymous and use the shared `HealthResponseWriter`. `/healthz/live` is liveness (self check only). `/healthz/ready` and `/healthz` are readiness, backed by `MongoHealthCheck`.

## CI/CD

- GitHub Actions: `.github/workflows/spms-dotnet.yml` builds, tests with a MongoDB service container, then publishes a container image.
- `azure-pipelines.yml`, `build.yml` and `deploy.yml` handle the CDK synth and deploy flow described in `README.md`.
- Specs live in `.kiro/specs/`.
