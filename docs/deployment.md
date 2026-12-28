# Deployment

This page covers the local Docker Compose flow and the AWS CDK pipeline flow. All values shown are placeholders or local development values. Set real values through environment variables or your secret store, and never commit them.

## Docker Compose

`docker-compose.yml` builds the app image from the `Dockerfile` and starts a MongoDB container.

| Service | Image | Notes |
|---|---|---|
| `backend` | Built from `Dockerfile`, tagged `spms:latest` | Host port `8085` maps to container port `8080`. Depends on `db`. |
| `db` | `mongo:8` | Root user `root` with a local example password. For local use only. |

The `backend` service sets these environment variables:

| Variable | Compose value |
|---|---|
| `ConnectionStrings__mongo` | `mongodb://root:<password>@db:27017`, matching the `db` service credentials |
| `AzureAd__ClientId` | Empty. Set it to your Microsoft Entra ID app registration client ID. |
| `AzureAd__ClientSecret` | Empty. Set it to the app registration client secret. |

Sign-in needs a real Entra ID app registration. Other `AzureAd` keys (`Instance`, `Domain`, `TenantId`, `CallbackPath`) come from `appsettings.json`. Override them with `AzureAd__<Key>` variables for your tenant.

The encryption key uses the default `Configuration` provider, which reads `EncryptSettings:SecretKey`. Set `EncryptSettings__SecretKey` for any deployment that holds real data, or choose another provider with `SecretProvider__Provider`. See [secret-providers.md](secret-providers.md). Changing the key or provider later makes existing credentials unreadable unless the new source returns the same key value.

Run:

```powershell
docker compose up --build
```

The app is then at `http://localhost:8085`. To send telemetry, add `OTEL_EXPORTER_OTLP_ENDPOINT` to the `backend` environment. See [monitoring.md](monitoring.md).

The `Dockerfile` has two stages. The build stage uses `mcr.microsoft.com/dotnet/sdk:10.0-preview-alpine`, runs `dotnet restore`, and publishes `SimplePasswordManagerService` in Release. The runtime stage uses `mcr.microsoft.com/dotnet/aspnet:10.0-preview-alpine` and starts `SimplePasswordManagerService.dll`. The app listens on port `8080`.

## CDK and pipeline flow

### Pipelines

| File | Role |
|---|---|
| `azure-pipelines.yml` | Entry point. Runs on `main` and on pull requests to `main`. Loads the `AWS` variable group. Always runs `build.yml`. Runs `deploy.yml` only for non-PR builds of `refs/heads/main`. Parameters: `awsCredentials` (default `AWS-Dev-AssumeRole`) and `region` (default `ap-southeast-1`). |
| `build.yml` | Installs .NET 10 SDK and the AWS CDK CLI, then runs `dotnet restore`, `dotnet build -c Release`, `cdk synth` in `SimplePasswordManagerService.Infra`, and a Docker build tagged `spms:$(Build.BuildId)`. |
| `deploy.yml` | Pushes the image `spms:$(Build.BuildId)` to the ECR repository `spms` with the `ECRPushImage@1` task, then runs `cdk deploy SimplePasswordManagerServiceInfraStack --require-approval never`. |
| `.github/workflows/spms-dotnet.yml` | GitHub Actions. Builds, tests with a MongoDB service container, publishes artifacts, and on push builds and pushes images to Docker Hub (`bervproject/spms`) and GitHub Container Registry. |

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

`cdk deploy` receives two stack parameters:

| Parameter | Source | Meaning |
|---|---|---|
| `imageTag` | `$(Build.BuildId)` | Image tag to deploy. |
| `secretArn` | Pipeline variable `SPMS_SECRET_ARN` | Full ARN of the AWS Secrets Manager secret that holds the app settings. |

AWS credentials for the CDK step come from the pipeline variables `AWS_ACCESS_KEY_ID` and `AWS_SECRET_ACCESS_KEY`, kept in the `AWS` variable group as secrets. Set `AWS_DEFAULT_REGION` to the `region` parameter.

### CDK stacks

The CDK app is in `SimplePasswordManagerService.Infra/` (`cdk.json`, sources under `src/SimplePasswordManagerServiceInfra/`). It defines two stacks.

| Stack | Resources |
|---|---|
| `SpmsRepo` | ECR repository `spms`. Mutable tags, KMS encryption, retained on stack deletion, scan on push off, and a lifecycle rule that expires untagged images after 7 days. Outputs the repository ARN. |
| `SimplePasswordManagerServiceInfraStack` | References the existing `spms` repository. Takes the `secretArn` and `imageTag` parameters. Creates an ECS task execution role (managed ECS execution policy plus `secretsmanager:GetSecretValue` on the given secret), an ECS task role with no extra permissions, and an ECS infrastructure role for ECS Express Mode. |

The ECS Express Mode service itself is commented out in `SimplePasswordManagerServiceInfraStack.cs`. As committed, the stack creates the roles only and does not run a service. When enabled, that definition passes `AzureAd__ClientId`, `AzureAd__ClientSecret`, and `ConnectionStrings__mongo` from keys in the Secrets Manager secret to the container, and sets `ASPNETCORE_FORWARDEDHEADERS_ENABLED`.

### First-time setup

1. Deploy the ECR stack once so the `spms` repository exists: `cdk deploy SpmsRepo` from `SimplePasswordManagerService.Infra/`. The pipeline deploys only `SimplePasswordManagerServiceInfraStack`.
2. Create the Secrets Manager secret that holds the app settings, and store its full ARN in the `SPMS_SECRET_ARN` pipeline variable.
3. Create the `AWS` variable group and the `AWS-Dev-AssumeRole` service connection in Azure DevOps.

### Local CDK commands

```powershell
cd SimplePasswordManagerService.Infra
cdk synth
cdk deploy SimplePasswordManagerServiceInfraStack --parameters imageTag=<tag> --parameters secretArn=<secret-arn>
```

To use the AWS Secrets Manager provider for the encryption key in an AWS deployment, grant the task role `secretsmanager:GetSecretValue` on the key secret. See [secret-providers.md](secret-providers.md).
