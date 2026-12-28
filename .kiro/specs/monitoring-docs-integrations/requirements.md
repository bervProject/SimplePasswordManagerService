# Requirements Document

## Introduction

This spec covers GitHub issues #1142 (Monitoring), #1134 (Integrate with third-parties), and #1140 (Documentation) for the Simple Password Manager Service. It adds a pluggable provider for the encryption key (Configuration, Azure Key Vault, AWS Secrets Manager, HashiCorp Vault), OpenTelemetry-based monitoring, and project documentation. The requirements describe behavior already committed in the design.

## Glossary

- **SPMS**: The Simple Password Manager Service web application.
- **Secret_Key**: The string used by CryptoManager to encrypt and decrypt stored credentials.
- **Secret_Provider**: The SPMS component that returns the Secret_Key from one configured source.
- **Provider_Name**: The value of `SecretProvider:Provider`. Valid values are `Configuration`, `AzureKeyVault`, `AwsSecretsManager`, and `HashiCorpVault`.
- **Options_Validator**: The SPMS component that validates the `SecretProvider` configuration section at startup.
- **Credential_Repo**: The SPMS repository that stores and reads encrypted credentials in MongoDB.
- **Telemetry_Module**: The SPMS component that configures OpenTelemetry traces, metrics, and logs.
- **OTLP_Endpoint**: The value of the `OTEL_EXPORTER_OTLP_ENDPOINT` environment variable.
- **Business_Metrics**: The counters published by the `SimplePasswordManagerService` meter.
- **Sensitive_Data**: Any Secret_Key, vault token, AppRole secret ID, credential email, credential password, or ciphertext.
- **Documentation_Set**: `README.md` and the files `configuration.md`, `architecture.md`, `monitoring.md`, `secret-providers.md`, and `deployment.md` under `docs/`.

## Requirements

### Requirement 1: Secret provider selection and validation

**User Story:** As an operator, I want to choose where the encryption key comes from by configuration, so that I can use the secret store my organization already runs.

#### Acceptance Criteria

1. WHERE `SecretProvider:Provider` is not set, THE SPMS SHALL use the `Configuration` Secret_Provider.
2. WHEN SPMS starts, THE Options_Validator SHALL accept only the four valid Provider_Name values.
3. IF the Provider_Name is not one of the valid values, THEN THE Options_Validator SHALL fail startup with an error that lists the valid values.
4. IF a required option of the selected Secret_Provider is missing or empty, THEN THE Options_Validator SHALL fail startup with an error that names the missing option.
5. THE SPMS SHALL register only the selected Secret_Provider.
6. IF the selected Secret_Provider fails to return a Secret_Key at startup, THEN THE SPMS SHALL fail startup and SHALL NOT fall back to another Secret_Provider.

### Requirement 2: Configuration provider

**User Story:** As a developer, I want the existing configuration-based key to keep working, so that current deployments and tests are not broken.

#### Acceptance Criteria

1. WHEN the Provider_Name is `Configuration`, THE Secret_Provider SHALL return the value of `EncryptSettings:SecretKey`.
2. IF `EncryptSettings:SecretKey` is missing, empty, or whitespace, THEN THE Secret_Provider SHALL fail with an error that names the setting and does not contain its value.

### Requirement 3: Azure Key Vault provider

**User Story:** As an operator on Azure, I want to keep the encryption key in Azure Key Vault, so that the key is not stored in application configuration.

#### Acceptance Criteria

1. WHEN the Provider_Name is `AzureKeyVault`, THE Secret_Provider SHALL return the value of the secret named by `SecretName` from the vault at `VaultUri`.
2. THE Secret_Provider SHALL authenticate to Azure Key Vault with the default Azure credential chain.
3. IF Azure Key Vault returns an error, THEN THE Secret_Provider SHALL fail with an error that names the vault URI and secret name.
4. IF the secret value is missing, empty, or whitespace, THEN THE Secret_Provider SHALL fail with an error that names the vault URI and secret name.

### Requirement 4: AWS Secrets Manager provider

**User Story:** As an operator on AWS, I want to keep the encryption key in AWS Secrets Manager, so that the key is not stored in application configuration.

#### Acceptance Criteria

1. WHEN the Provider_Name is `AwsSecretsManager`, THE Secret_Provider SHALL return the string value of the secret identified by `SecretId` in `Region`.
2. THE Secret_Provider SHALL authenticate to AWS with the default AWS credential chain.
3. IF AWS Secrets Manager returns an error, THEN THE Secret_Provider SHALL fail with an error that names the region and secret ID.
4. IF the secret string is missing, empty, or whitespace, THEN THE Secret_Provider SHALL fail with an error that names the region and secret ID.

### Requirement 5: HashiCorp Vault provider

**User Story:** As an operator running HashiCorp Vault, I want to keep the encryption key in Vault, so that I can use Vault policies and auditing for it.

#### Acceptance Criteria

1. WHEN the Provider_Name is `HashiCorpVault`, THE Secret_Provider SHALL read the KV v2 secret at `MountPoint` and `Path` from the Vault at `Address` and return the string in `Field`.
2. WHERE `MountPoint` is not set, THE Secret_Provider SHALL use `secret`.
3. WHERE `Field` is not set, THE Secret_Provider SHALL use `key`.
4. WHERE `AuthMethod` is `Token`, THE Secret_Provider SHALL authenticate with `Token`.
5. WHERE `AuthMethod` is `AppRole`, THE Secret_Provider SHALL authenticate with `RoleId` and `SecretId`.
6. IF Vault returns an error, THEN THE Secret_Provider SHALL fail with an error that names the Vault address, mount point, and path.
7. IF the field is missing, empty, or whitespace, THEN THE Secret_Provider SHALL fail with an error that names the Vault address, mount point, path, and field.

### Requirement 6: Key resolution and use

**User Story:** As a user, I want my stored credentials to stay readable after the provider change, so that I do not lose data.

#### Acceptance Criteria

1. WHEN SPMS starts successfully, THE Secret_Provider SHALL have resolved the Secret_Key once.
2. WHEN `GetKeyAsync` is called more than once in one process, THE Secret_Provider SHALL call the external source at most once.
3. WHEN Credential_Repo encrypts or decrypts a credential, THE Credential_Repo SHALL use the Secret_Key from the Secret_Provider.
4. WHEN a credential is created and then read with decryption by the same user, THE Credential_Repo SHALL return the original email and password.
5. THE Credential_Repo SHALL NOT write ciphertext to logs.

### Requirement 7: Sensitive data redaction

**User Story:** As a security-minded operator, I want secrets kept out of errors and logs, so that failures do not leak keys.

#### Acceptance Criteria

1. THE Secret_Provider SHALL NOT include Sensitive_Data in any exception message.
2. THE Secret_Provider SHALL NOT include Sensitive_Data in any log entry.
3. THE Options_Validator SHALL NOT include Sensitive_Data in any validation message.

### Requirement 8: Distributed tracing

**User Story:** As an operator, I want request traces, so that I can find slow or failing requests.

#### Acceptance Criteria

1. WHEN SPMS handles an HTTP request, THE Telemetry_Module SHALL record a server span for that request.
2. WHEN SPMS calls MongoDB, THE Telemetry_Module SHALL record a span for that call.
3. WHEN SPMS makes an outgoing HTTP request, THE Telemetry_Module SHALL record a client span for that request.
4. WHEN SPMS handles a request whose path starts with `/healthz`, THE Telemetry_Module SHALL NOT record a span for that request.

### Requirement 9: Metrics

**User Story:** As an operator, I want metrics, so that I can alert on load and failures.

#### Acceptance Criteria

1. THE Telemetry_Module SHALL publish ASP.NET Core, HttpClient, and .NET runtime metrics.
2. WHEN a credential is created, THE Telemetry_Module SHALL increment the `credentials_created` counter by 1.
3. WHEN a credential is read, THE Telemetry_Module SHALL increment the `credentials_read` counter by 1.
4. WHEN a credential is deleted, THE Telemetry_Module SHALL increment the `credentials_deleted` counter by 1.
5. WHEN a Secret_Provider fails to return a Secret_Key, THE Telemetry_Module SHALL increment the `secret_provider_failures` counter by 1 with a `provider` tag set to the Provider_Name.
6. THE Telemetry_Module SHALL NOT tag Business_Metrics with a user ID, email, or site URL.

### Requirement 10: Logs and export configuration

**User Story:** As an operator, I want to turn telemetry export on with standard settings, so that I can use any OTLP-compatible backend.

#### Acceptance Criteria

1. WHILE the OTLP_Endpoint is set, THE Telemetry_Module SHALL export traces, metrics, and logs to it over OTLP.
2. WHILE the OTLP_Endpoint is not set, THE Telemetry_Module SHALL NOT export telemetry.
3. WHERE `OTEL_SERVICE_NAME` is not set, THE Telemetry_Module SHALL use `spms` as the service name.
4. IF the OTLP_Endpoint is unreachable, THEN THE SPMS SHALL continue to serve requests.
5. THE Telemetry_Module SHALL send application logs written through `ILogger` to the OpenTelemetry log pipeline.

### Requirement 11: Telemetry privacy

**User Story:** As a security-minded operator, I want telemetry free of user secrets, so that a monitoring backend does not become a data leak.

#### Acceptance Criteria

1. THE Telemetry_Module SHALL NOT include Sensitive_Data in any span attribute.
2. THE Telemetry_Module SHALL NOT include Sensitive_Data in any metric tag.
3. THE Telemetry_Module SHALL NOT include Sensitive_Data in any exported log record.

### Requirement 12: Documentation

**User Story:** As a new contributor or operator, I want clear documentation, so that I can run, configure, and monitor SPMS without reading the source.

#### Acceptance Criteria

1. THE Documentation_Set SHALL include `README.md` and the five files under `docs/` named in the Glossary.
2. THE `README.md` SHALL link to each file under `docs/`.
3. THE `docs/configuration.md` SHALL list every configuration key read by SPMS with its environment variable form, whether it is required, and whether it is a secret.
4. THE `docs/secret-providers.md` SHALL describe setup and required permissions for each of the four Provider_Name values.
5. THE `docs/monitoring.md` SHALL list the supported OpenTelemetry environment variables and the name of each Business_Metrics counter.
6. THE `docs/architecture.md` SHALL describe the project layout and the startup flow for the Secret_Key.
7. THE `docs/deployment.md` SHALL describe the Docker Compose and CDK deployment flows.
8. THE `README.md` SHALL NOT list Azure Key Vault or AWS Secrets Manager as planned once they are implemented.
9. THE Documentation_Set SHALL NOT contain real secret values.
