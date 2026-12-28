# Architecture

SPMS is a Blazor Server app on .NET 10. It stores per-user encrypted credentials in MongoDB. Users sign in with Microsoft Entra ID. The encryption key comes from a pluggable secret provider.

## Project layout

| Path | Purpose |
|---|---|
| `SimplePasswordManagerService/` | Web app. `Program.cs` (minimal hosting), Razor components in `Pages/` and `Shared/`, `Healths/` (health checks and response writer), `Monitoring/` (OpenTelemetry setup). |
| `SimplePasswordManagerService.Business/` | Domain code. `Models/`, `Repositories/` (`ICredentialRepo`, `CredentialRepo`), `Secrets/` (secret key providers, options, validator), `Monitoring/` (`SpmsMetrics`), `Utils/CryptoManager.cs`. |
| `SimplePasswordManagerService.Business.Tests/` | Unit and property tests. |
| `SimplePasswordManagerService.Integration.Tests/` | Tests using `WebApplicationFactory<Program>` against a real MongoDB. |
| `SimplePasswordManagerService.Infra/` | AWS CDK (C#) stacks for ECR and deployment. `cdk.out/` is generated output. |

The solution file is `SimplePasswordManagerService.sln`. `Program` is declared `public partial` so tests can use `WebApplicationFactory<Program>`.

## Components

```mermaid
flowchart LR
  subgraph App[SPMS Web App]
    P[Program.cs]
    T[Telemetry setup]
    SP[SecretKeyProviderFactory]
    R[CredentialRepo]
    H[Health checks]
  end
  P --> T
  P --> SP
  SP -->|selected one| CFG[ConfigurationSecretKeyProvider]
  SP -->|selected one| AKV[AzureKeyVaultSecretKeyProvider]
  SP -->|selected one| ASM[AwsSecretsManagerSecretKeyProvider]
  SP -->|selected one| HCV[HashiCorpVaultSecretKeyProvider]
  R -->|GetKey| SP
  R --> M[(MongoDB)]
  T -->|OTLP| C[OpenTelemetry Collector or backend]
  H --> M
  AKV --> AZ[Azure Key Vault]
  ASM --> AWS[AWS Secrets Manager]
  HCV --> HV[HashiCorp Vault KV v2]
```

In the code, the provider selection is the `AddSecretKeyProvider` extension. It registers only the selected provider.

## Request flow

1. The browser calls the app. Forwarded headers (`X-Forwarded-For`, `X-Forwarded-Proto`) are applied first.
2. Authentication (OpenID Connect through Microsoft Identity Web) and authorization run. A fallback policy requires a signed-in user on every route.
3. The three health routes `/healthz/live`, `/healthz/ready`, and `/healthz` are the exception. They allow anonymous access. See the health checks section of the [README](../README.md).
4. Authenticated requests reach the Blazor hub or a Razor page (`Index`, `Secrets`, `AddSecret`).
5. The page calls `ICredentialRepo`. Every repository method takes the `userId` of the signed-in user, so one user cannot read another user's credentials.
6. `CredentialRepo` reads or writes the `credentials` collection in the `spms` MongoDB database. It encrypts email and password with `CryptoManager` and the secret key before a write, and decrypts after a read when decryption is requested.
7. The repository increments the business counters (`credentials_created`, `credentials_read`, `credentials_deleted`). See [monitoring.md](monitoring.md).

## Secret key startup flow

The encryption key is resolved once during startup and cached for the life of the process.

```mermaid
sequenceDiagram
  participant Prog as Program.cs
  participant Opt as SecretProviderOptions
  participant Prov as ISecretKeyProvider
  participant Ext as External provider
  Prog->>Opt: Bind SecretProvider section
  Prog->>Opt: Validate (provider name, required fields)
  alt invalid or unknown provider
    Opt-->>Prog: OptionsValidationException (startup fails)
  else valid
    Prog->>Prov: Register selected provider
    Prog->>Prov: GetKeyAsync
    Prov->>Ext: Fetch secret
    alt fetch fails
      Prov-->>Prog: SecretProviderException (startup fails)
    else ok
      Prov-->>Prog: key cached for process lifetime
    end
  end
```

Rules:

- `SecretProvider:Provider` defaults to `Configuration`, which reads `EncryptSettings:SecretKey`.
- Valid names are `Configuration`, `AzureKeyVault`, `AwsSecretsManager`, and `HashiCorpVault`. An unknown name or a blank required option fails startup with a message that names the problem.
- A provider that cannot return a key stops the app. There is no fallback to another provider. The failure increments the `secret_provider_failures` counter with a `provider` tag.
- After startup, a vault outage has no effect, because the key is already cached.
- Error messages and logs never contain the key, tokens, or ciphertext.

Provider setup and permissions are in [secret-providers.md](secret-providers.md). Configuration keys are in [configuration.md](configuration.md).
