# Implementation Plan: Monitoring, Documentation, and Third-Party Integrations

## Overview

Implementation is in C# on .NET 10 with 2-space indentation. Property tests use FsCheck with xUnit, at least 100 iterations each. Mocked SDK clients use the mocking library already used by the test projects, or NSubstitute if none exists. Business code goes in `SimplePasswordManagerService.Business`, web wiring in `SimplePasswordManagerService`, and tests in the two existing test projects.

## Tasks

- [x] 1. Build the secret provider foundation
  - [x] 1.1 Create the provider types in `Business/Secrets/`
    - Add `ISecretKeyProvider`, `SecretProviderOptions` with nested option classes, and `SecretProviderException`.
    - _Requirements: 1.1, 1.2, 6.1_
  - [x] 1.2 Implement `SecretProviderOptionsValidator`
    - Reject unknown provider names with a message listing the valid names.
    - Reject blank required options of the selected provider with a message naming the option.
    - Keep Sensitive_Data out of messages.
    - _Requirements: 1.2, 1.3, 1.4, 7.3_
  - [x] 1.3 Implement a caching base class and `ConfigurationSecretKeyProvider`
    - The base class calls the external source once and caches the result, and rejects blank values.
    - The Configuration provider reads `EncryptSettings:SecretKey`.
    - _Requirements: 2.1, 2.2, 6.2_
  - [x] 1.4 Write property test for unknown provider names
    - **Property 1: Unknown provider names are rejected**
    - **Validates: Requirements 1.3**
  - [x] 1.5 Write property test for blank required options
    - **Property 2: Blank required options are rejected**
    - **Validates: Requirements 1.4**
  - [x] 1.6 Write property test for the Configuration provider
    - **Property 3: Configuration provider returns the configured key**
    - **Validates: Requirements 2.1**
  - [x] 1.7 Write property test for single external call
    - **Property 5: The external source is called at most once**
    - **Validates: Requirements 6.2**

- [x] 2. Implement the external providers
  - [x] 2.1 Implement `AzureKeyVaultSecretKeyProvider`
    - Use `SecretClient` with `DefaultAzureCredential`. Wrap SDK errors in `SecretProviderException` naming the vault URI and secret name.
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 7.1, 7.2_
  - [x] 2.2 Implement `AwsSecretsManagerSecretKeyProvider`
    - Use `IAmazonSecretsManager` with the default credential chain. Wrap SDK errors naming the region and secret ID.
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 7.1, 7.2_
  - [x] 2.3 Implement `HashiCorpVaultSecretKeyProvider`
    - Use VaultSharp to read KV v2. Support `Token` and `AppRole`, default `MountPoint` to `secret` and `Field` to `key`. Wrap errors naming the address, mount point, path, and field.
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6, 5.7, 7.1, 7.2_
  - [x] 2.4 Write unit tests for the three providers with mocked clients
    - Cover success, SDK error, blank value, Vault defaults, and both Vault auth methods.
    - _Requirements: 3.1, 3.3, 4.1, 4.3, 5.1, 5.2, 5.3, 5.4, 5.5, 5.6_
  - [x] 2.5 Write property test for blank keys across providers
    - **Property 4: Blank keys are rejected by every provider**
    - **Validates: Requirements 2.2, 3.4, 4.4, 5.7**
  - [x] 2.6 Write property test for redaction
    - **Property 7: Sensitive data never appears in errors or logs**
    - **Validates: Requirements 7.1, 7.2, 7.3**

- [x] 3. Checkpoint: provider code
  - Run `dotnet build` and `dotnet test` for the Business test project. Ask the user if questions arise.

- [x] 4. Wire providers into the application
  - [x] 4.1 Add `AddSecretKeyProvider` extension
    - Register only the selected provider, bind and validate `SecretProviderOptions` on start.
    - _Requirements: 1.1, 1.5_
  - [x] 4.2 Update `CredentialRepo` to use `ISecretKeyProvider`
    - Replace `_settings.SecretKey` use and remove the log line that writes ciphertext. Keep `ICredentialRepo` signatures and `userId` scoping unchanged.
    - _Requirements: 6.3, 6.5_
  - [x] 4.3 Update `Program.cs`
    - Register the provider, resolve the key at startup, and fail startup with no fallback on error.
    - Keep `public partial class Program`.
    - _Requirements: 1.6, 6.1_
  - [x] 4.4 Write property test for the round trip
    - **Property 6: Encrypt and decrypt round trip**
    - **Validates: Requirements 6.4**
  - [x] 4.5 Write startup tests with `WebApplicationFactory<Program>`
    - Cover the default provider, only the selected provider registered, failing provider stops the host, and no ciphertext in logs.
    - _Requirements: 1.1, 1.5, 1.6, 6.1, 6.5_

- [x] 5. Add monitoring
  - [x] 5.1 Add `AddSpmsTelemetry` and `SpmsMetrics`
    - Add the OpenTelemetry packages. Register ASP.NET Core, HttpClient, MongoDB, and runtime instrumentation, and the OpenTelemetry logging provider.
    - Add the OTLP exporter only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Default the service name to `spms`. Filter out `/healthz` requests from traces.
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 9.1, 10.1, 10.2, 10.3, 10.5_
  - [x] 5.2 Record business metrics
    - Increment the three credential counters in the repository path and `secret_provider_failures` with a `provider` tag on provider failure. Use no user-specific tags.
    - _Requirements: 9.2, 9.3, 9.4, 9.5, 9.6_
  - [x] 5.3 Write property test for counters
    - **Property 8: Business counters equal the number of operations**
    - **Validates: Requirements 9.2, 9.3, 9.4**
  - [x] 5.4 Write property test for telemetry privacy
    - **Property 9: Telemetry excludes user and credential data**
    - **Validates: Requirements 9.6, 11.1, 11.2, 11.3**
  - [x] 5.5 Write telemetry example and integration tests
    - Cover server, Mongo, and client spans, no span for `/healthz`, no exporter without an endpoint, default service name, log pipeline, meter registration, and unreachable endpoint.
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 9.1, 9.5, 10.1, 10.2, 10.3, 10.4, 10.5_

- [x] 6. Checkpoint: code complete
  - Run `dotnet build -c Release` and `dotnet test` with the MongoDB environment from `AGENTS.md`. Ask the user if questions arise.

- [x] 7. Write documentation
  - [x] 7.1 Write `docs/configuration.md`
    - List every key with its `__` environment variable form, required or optional, and secret or not.
    - _Requirements: 12.1, 12.3, 12.9_
  - [x] 7.2 Write `docs/secret-providers.md`
    - Cover setup and required permissions for Configuration, Azure Key Vault, AWS Secrets Manager, and HashiCorp Vault, and a key rotation note.
    - _Requirements: 12.1, 12.4, 12.9_
  - [x] 7.3 Write `docs/monitoring.md`
    - Cover the OpenTelemetry variables, the four business counters, and an example collector setup.
    - _Requirements: 12.1, 12.5, 12.9_
  - [x] 7.4 Write `docs/architecture.md` and `docs/deployment.md`
    - Architecture: project layout and the secret key startup flow. Deployment: Docker Compose and CDK flows.
    - _Requirements: 12.1, 12.6, 12.7, 12.9_
  - [x] 7.5 Update `README.md`
    - Link every file under `docs/`, remove the "Planned" storage list, and keep the existing health check and pipeline sections.
    - _Requirements: 12.2, 12.8_
  - [x] 7.6 Add documentation checks
    - Add a test that every configuration key read in code appears in `docs/configuration.md`. Add a link check step to the GitHub Actions workflow.
    - _Requirements: 12.2, 12.3_

- [x] 8. Final checkpoint
  - Confirm all tests pass and the documentation matches the implemented behavior. Ask the user if questions arise.

## Notes

- Tasks marked `*` are optional and can be skipped for a faster first pass.
- Integration tests call `DeleteMany` on `spms.credentials`, so never run them against a database with real data.
- Switching an existing deployment to another provider only works if the new provider returns the same key value that encrypted the stored data.
- Optional dependencies to add: `Azure.Security.KeyVault.Secrets`, `Azure.Identity`, `AWSSDK.SecretsManager`, `VaultSharp`, `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Instrumentation.Runtime`, `MongoDB.Driver.Core.Extensions.OpenTelemetry`, `FsCheck.Xunit`.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "1.3"] },
    { "id": 2, "tasks": ["1.4", "1.5", "1.6", "1.7", "2.1", "2.2", "2.3", "5.1"] },
    { "id": 3, "tasks": ["2.4", "2.5", "2.6", "4.1"] },
    { "id": 4, "tasks": ["3", "4.2", "4.3"] },
    { "id": 5, "tasks": ["4.4", "4.5", "5.2"] },
    { "id": 6, "tasks": ["5.3", "5.4", "5.5", "6"] },
    { "id": 7, "tasks": ["7.1", "7.2", "7.3", "7.4"] },
    { "id": 8, "tasks": ["7.5", "7.6"] },
    { "id": 9, "tasks": ["8"] }
  ]
}
```
