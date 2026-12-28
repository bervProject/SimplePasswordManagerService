# Design Document

## Overview

This spec covers three GitHub issues for the Simple Password Manager Service (SPMS). The issues have titles only, so the scope below is an assumption agreed with the user.

| Issue | Title | Scope in this spec |
|---|---|---|
| #1142 | Monitoring | OpenTelemetry traces, metrics, and logs exported over OTLP, plus a small set of SPMS business metrics. Builds on the existing `/healthz` endpoints. |
| #1134 | Integrate with third-parties | A pluggable secret key provider for the encryption key. Providers: Configuration (default, current behavior), Azure Key Vault, AWS Secrets Manager, HashiCorp Vault. |
| #1140 | Documentation | README and `docs/` pages for configuration, architecture, monitoring, secret providers, and deployment. |

### Key decisions

1. **Third-party integration targets the encryption key, not credential storage.** `CredentialRepo` has `// TODO: using secret managers` next to each `CryptoManager` call, and the key comes from `EncryptSettings:SecretKey`. A provider abstraction answers that TODO with the smallest change. Credentials stay in MongoDB. Moving credential storage itself into a vault is out of scope and would be a separate spec.
2. **One `ISecretKeyProvider` interface, selected by configuration.** Only the selected provider is registered, so unused SDKs do not run and need no credentials.
3. **Key is resolved at startup and cached.** Failure to fetch the key at startup is fatal for the selected provider (fail fast). The app never falls back silently to another provider.
4. **OpenTelemetry with OTLP.** It is vendor neutral and works with Azure Monitor, AWS (via the ADOT collector), Grafana, and others. Export is off unless an endpoint is configured.
5. **Telemetry never contains secrets or credential data.** This includes keys, emails, passwords, and ciphertext.
6. **HashiCorp Vault uses the KV v2 secrets engine over HTTP**, through the `VaultSharp` library.

## Architecture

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

### Startup flow for the secret key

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

## Components and Interfaces

### 1. Secret key providers (`SimplePasswordManagerService.Business/Secrets/`)

```csharp
public interface ISecretKeyProvider
{
  /// <summary>Returns the encryption key. Cached after the first successful call.</summary>
  Task<string> GetKeyAsync(CancellationToken cancellationToken = default);
}

public class SecretProviderOptions
{
  public const string SectionName = "SecretProvider";
  public string Provider { get; set; } = "Configuration"; // Configuration | AzureKeyVault | AwsSecretsManager | HashiCorpVault
  public AzureKeyVaultOptions AzureKeyVault { get; set; } = new();
  public AwsSecretsManagerOptions AwsSecretsManager { get; set; } = new();
  public HashiCorpVaultOptions HashiCorpVault { get; set; } = new();
}
```

| Provider | Options | Authentication | Library |
|---|---|---|---|
| `Configuration` | `EncryptSettings:SecretKey` (existing) | None | None |
| `AzureKeyVault` | `VaultUri`, `SecretName` | `DefaultAzureCredential` (managed identity, env, developer sign-in) | `Azure.Security.KeyVault.Secrets`, `Azure.Identity` |
| `AwsSecretsManager` | `Region`, `SecretId` | AWS default credential chain (IAM role, env) | `AWSSDK.SecretsManager` |
| `HashiCorpVault` | `Address`, `MountPoint` (default `secret`), `Path`, `Field` (default `key`), `AuthMethod` (`Token` or `AppRole`), `Token`, `RoleId`, `SecretId` | Token or AppRole supplied by environment variables | `VaultSharp` |

Rules shared by all providers:

- Each external provider wraps its SDK exceptions in `SecretProviderException` with a message that names the provider and the secret location (vault URI, secret name) but never the secret value, token, or AppRole `SecretId`.
- A missing, empty, or whitespace key value is an error.
- The result is cached in a `Lazy<Task<string>>`-style field, so the vault is called once per process.
- `HashiCorpVault` reads KV v2 at `{MountPoint}/data/{Path}` and returns the string in `Field`.

### 2. `CredentialRepo` change

`CredentialRepo` gets `ISecretKeyProvider` through its constructor and uses it where it now reads `_settings.SecretKey`. `ICredentialRepo` method signatures do not change, so Razor pages and tests keep working. The key is resolved at startup and stored, so the synchronous repository methods do not block on network calls.

Registration in `Program.cs`:

```csharp
builder.Services.AddOptions<SecretProviderOptions>()
  .Bind(builder.Configuration.GetSection(SecretProviderOptions.SectionName))
  .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SecretProviderOptions>, SecretProviderOptionsValidator>();
builder.Services.AddSecretKeyProvider(builder.Configuration); // extension: registers the selected provider only
```

The existing line that logs the encrypted email in `CreateCredentials` writes ciphertext to the log. It is removed as part of this work so the telemetry rule holds.

### 3. Monitoring (`SimplePasswordManagerService/Monitoring/`)

```csharp
public static class TelemetryExtensions
{
  public static IServiceCollection AddSpmsTelemetry(this IServiceCollection services, IConfiguration config);
}

public static class SpmsMetrics
{
  public const string MeterName = "SimplePasswordManagerService";
  // Counter<long> credentials_created, credentials_deleted, credentials_read
  // Counter<long> secret_provider_failures (tag: provider)
}
```

Signals:

| Signal | Sources |
|---|---|
| Traces | ASP.NET Core, `HttpClient`, MongoDB driver (`MongoDB.Driver.Core.Extensions.OpenTelemetry`) |
| Metrics | ASP.NET Core, `HttpClient`, .NET runtime, and the `SimplePasswordManagerService` meter |
| Logs | `ILogger` through the OpenTelemetry logging provider |

Configuration (standard OpenTelemetry environment variables, so no custom keys are needed):

| Variable | Effect |
|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | If set, the OTLP exporter is added. If unset, no exporter is added and nothing is sent. |
| `OTEL_SERVICE_NAME` | Service name. Defaults to `spms`. |
| `OTEL_EXPORTER_OTLP_HEADERS` | Auth headers for the backend. Secret. Never committed. |

Health check requests (`/healthz*`) are excluded from traces to avoid probe noise. Metrics are tagged by operation only. They are never tagged by user ID, email, or site URL, which keeps cardinality low and avoids leaking user data.

### 4. Documentation (`README.md`, `docs/`)

| File | Content |
|---|---|
| `README.md` | Overview, quick start, link index. Keeps the existing health check and pipeline sections. Removes the "Planned" storage list and points to the secret providers page. |
| `docs/configuration.md` | Every configuration key and its environment variable form (`__` separator), with required/optional and secret/non-secret marked. |
| `docs/architecture.md` | Project layout, request flow, and the diagrams above. |
| `docs/monitoring.md` | Health endpoints (link to README), OpenTelemetry variables, metric names, and an example collector setup. |
| `docs/secret-providers.md` | Per-provider setup, permissions needed (Key Vault `get` on secrets, `secretsmanager:GetSecretValue`, Vault read policy), and a key rotation note. |
| `docs/deployment.md` | Docker Compose and the CDK pipeline summary. |

## Data Models

```json
// SecretProvider section (appsettings or environment variables)
{
  "SecretProvider": {
    "Provider": "HashiCorpVault",
    "AzureKeyVault": { "VaultUri": "https://example.vault.azure.net/", "SecretName": "spms-encrypt-key" },
    "AwsSecretsManager": { "Region": "ap-southeast-1", "SecretId": "spms/encrypt-key" },
    "HashiCorpVault": {
      "Address": "https://vault.example.com:8200",
      "MountPoint": "secret",
      "Path": "spms",
      "Field": "key",
      "AuthMethod": "AppRole"
    }
  }
}
```

Vault `Token`, `RoleId`, and `SecretId` come only from environment variables (for example `SecretProvider__HashiCorpVault__Token`). Committed files hold no secret values.

The MongoDB data model and `Credentials` model do not change. Existing data stays readable as long as the new provider returns the same key value that was used to encrypt it.

## Error Handling

| Condition | Behavior |
|---|---|
| `SecretProvider:Provider` is unknown | Startup fails with an options validation error that lists the valid names. |
| Selected provider is missing a required option | Startup fails with an error naming the missing option. |
| Provider returns an error or empty key at startup | Startup fails with `SecretProviderException`. No fallback to another provider. |
| Vault unreachable after startup | No effect. The key is already cached. |
| OTLP endpoint unreachable | The app keeps serving. The exporter drops data and logs its own warning. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` not set | Telemetry instrumentation runs, no export happens. |

Secret values, tokens, and ciphertext are excluded from every exception message, log line, trace attribute, and metric tag.

## Correctness Properties

*A property is a statement that holds for all valid inputs. Each property below maps to one FsCheck property test with at least 100 iterations.*

### Property 1: Unknown provider names are rejected

*For any* string that is not one of `Configuration`, `AzureKeyVault`, `AwsSecretsManager`, or `HashiCorpVault`, the Options_Validator fails, and the failure message lists the four valid names.

**Validates: Requirements 1.3**

### Property 2: Blank required options are rejected

*For any* valid Provider_Name and any required option of that provider set to null, empty, or whitespace, the Options_Validator fails and the failure message names that option.

**Validates: Requirements 1.4**

### Property 3: Configuration provider returns the configured key

*For any* non-blank string set as `EncryptSettings:SecretKey`, the Configuration Secret_Provider returns that exact string.

**Validates: Requirements 2.1**

### Property 4: Blank keys are rejected by every provider

*For any* provider and any key value that is null, empty, or whitespace, `GetKeyAsync` fails with an error that names the setting or secret location.

**Validates: Requirements 2.2, 3.4, 4.4, 5.7**

### Property 5: The external source is called at most once

*For any* number N of `GetKeyAsync` calls (N of 1 or more) on one provider instance, the external source receives at most one request, and every call returns the same key.

**Validates: Requirements 6.2**

### Property 6: Encrypt and decrypt round trip

*For any* credential email and password, creating a credential and then reading it with decryption for the same user returns the original email and password.

**Validates: Requirements 6.4**

### Property 7: Sensitive data never appears in errors or logs

*For any* generated Sensitive_Data value used as key, token, or AppRole secret ID, and any provider failure or validation failure, the exception message, validation message, and captured log entries do not contain that value.

**Validates: Requirements 7.1, 7.2, 7.3**

### Property 8: Business counters equal the number of operations

*For any* sequence of create, read, and delete operations, each of `credentials_created`, `credentials_read`, and `credentials_deleted` equals the number of successful operations of its kind.

**Validates: Requirements 9.2, 9.3, 9.4**

### Property 9: Telemetry excludes user and credential data

*For any* generated user ID, email, password, and site URL used in a request, no exported span attribute, metric tag, or log record contains any of those values.

**Validates: Requirements 9.6, 11.1, 11.2, 11.3**

### Requirement coverage by non-property tests

| Requirements | Test type |
|---|---|
| 1.1, 1.2, 1.5, 1.6, 6.1, 6.3, 6.5 | Unit and host startup example tests |
| 3.1, 3.3, 4.1, 4.3, 5.1, 5.4, 5.5, 5.6 | Unit tests with mocked SDK clients. Vault 5.1 also has an optional dev-mode container test. |
| 5.2, 5.3 | Edge case unit tests for defaults |
| 3.2, 4.2 | Not tested directly. Covered by review of the SDK wiring. |
| 8.1, 8.3, 8.4, 9.5, 10.2, 10.3, 10.5 | `WebApplicationFactory<Program>` with in-memory exporters |
| 8.2, 10.1, 10.4 | Integration tests with MongoDB or an OTLP receiver |
| 9.1 | Smoke test that the meters are registered |
| 12.1, 12.2, 12.8, 12.9 | CI smoke checks: file existence, link check, text search, secret scan |
| 12.3 | Example test comparing configuration keys in code with `docs/configuration.md` |
| 12.4 to 12.7 | Manual content review |

## Testing Strategy

Property-based testing is limited here. The work is mostly configuration, SDK wiring, and documentation, where behavior does not vary meaningfully over generated input. Two areas have input-dependent logic and get property tests with FsCheck (100 or more iterations): options validation and error message redaction. The correctness properties and the criterion-by-criterion classification are produced after the requirements are written, so they trace to numbered acceptance criteria.

| Area | Test type |
|---|---|
| `SecretProviderOptionsValidator` | Unit tests plus a property test (any provider name outside the valid set is rejected). |
| `ConfigurationSecretKeyProvider` | Unit tests: returns the configured key, errors on empty key. |
| Azure Key Vault, AWS Secrets Manager, HashiCorp Vault providers | Unit tests with the SDK client mocked: success, not found, auth failure, empty value, caching (one call for many `GetKeyAsync` calls), redaction of secret values in `SecretProviderException`. |
| `HashiCorpVault` provider | Optional integration test against a Vault dev-mode container, run only when `VAULT_ADDR` is set. |
| `CredentialRepo` with provider | Existing `CryptoManagerTest` and integration tests still pass with the `Configuration` provider. Add a round trip test: create then read with decrypt returns the original values. |
| Telemetry | Integration test with `WebApplicationFactory<Program>` and an in-memory exporter: a request produces a server span, `/healthz/live` produces none, a created credential increments `credentials_created`, and no span attribute or metric tag contains the test email or password. |
| Startup failure | Integration test: unknown provider name makes host build fail. |
| Documentation | Review checklist: every configuration key in code appears in `docs/configuration.md`. Markdown links resolve. This is checked in CI with a link checker step. |

Integration tests keep using the MongoDB and environment variables described in `AGENTS.md`. They must never point at a database with real data.
