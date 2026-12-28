# Configuration reference

SPMS reads its settings from the standard ASP.NET Core configuration sources. Later sources override earlier ones:

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. User secrets (Development only)
4. Environment variables
5. Command-line arguments

In containers and deployments, use environment variables. Replace each `:` in the key with `__` (double underscore). For example, `SecretProvider:HashiCorpVault:Address` becomes `SecretProvider__HashiCorpVault__Address`.

Do not commit secret values. Supply every key marked **Secret** through environment variables, user secrets, or your platform's secret store. The examples below use placeholders only.

Keys that are not listed here are not read by the application code.

## Core settings

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `ConnectionStrings:mongo` | `ConnectionStrings__mongo` | Required | Secret | MongoDB connection string. It often contains a user name and password. If it is empty, no MongoDB client is registered and the app cannot store credentials. |

## Encryption key (`EncryptSettings`)

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `EncryptSettings:SecretKey` | `EncryptSettings__SecretKey` | Required only when `SecretProvider:Provider` is `Configuration` (the default). Not read by other providers. | Secret | Key used to encrypt and decrypt stored credentials. Changing it makes existing stored data unreadable. |

## Microsoft Entra ID sign-in (`AzureAd`)

These keys are bound by Microsoft.Identity.Web (`AddMicrosoftIdentityWebApp`). The ones listed are the ones this project sets or relies on.

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `AzureAd:Instance` | `AzureAd__Instance` | Optional | Non-secret | Authority host. Example: `https://login.microsoftonline.com/`. |
| `AzureAd:Domain` | `AzureAd__Domain` | Optional | Non-secret | Primary domain of the tenant. |
| `AzureAd:TenantId` | `AzureAd__TenantId` | Required | Non-secret | Directory (tenant) ID. |
| `AzureAd:ClientId` | `AzureAd__ClientId` | Required | Non-secret | Application (client) ID of the app registration. |
| `AzureAd:ClientSecret` | `AzureAd__ClientSecret` | Required | Secret | Client secret of the app registration. |
| `AzureAd:CallbackPath` | `AzureAd__CallbackPath` | Optional | Non-secret | Redirect path for the OpenID Connect sign-in. Example: `/signin-oidc`. |

The committed `appsettings.json` holds development values for these keys. Override them in every real deployment.

## Secret key provider (`SecretProvider`)

`SecretProvider:Provider` selects where the encryption key comes from. Only the selected provider is registered, and its options are validated at startup. If the provider name is unknown, a required option is blank, or the key cannot be read, startup fails with no fallback to another provider. Error messages name the option but never print its value.

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `SecretProvider:Provider` | `SecretProvider__Provider` | Optional (default `Configuration`) | Non-secret | One of `Configuration`, `AzureKeyVault`, `AwsSecretsManager`, `HashiCorpVault`. |

### Azure Key Vault (`SecretProvider:Provider=AzureKeyVault`)

Authenticates with `DefaultAzureCredential`, so no credential key is read from SPMS configuration.

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `SecretProvider:AzureKeyVault:VaultUri` | `SecretProvider__AzureKeyVault__VaultUri` | Required | Non-secret | Vault URI. Example: `https://<vault-name>.vault.azure.net/`. |
| `SecretProvider:AzureKeyVault:SecretName` | `SecretProvider__AzureKeyVault__SecretName` | Required | Non-secret | Name of the secret that holds the encryption key. |

### AWS Secrets Manager (`SecretProvider:Provider=AwsSecretsManager`)

Authenticates with the default AWS credential chain, so no credential key is read from SPMS configuration.

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `SecretProvider:AwsSecretsManager:Region` | `SecretProvider__AwsSecretsManager__Region` | Required | Non-secret | AWS region. Example: `us-east-1`. |
| `SecretProvider:AwsSecretsManager:SecretId` | `SecretProvider__AwsSecretsManager__SecretId` | Required | Non-secret | Name or ARN of the secret that holds the encryption key. |

### HashiCorp Vault (`SecretProvider:Provider=HashiCorpVault`)

Reads a KV v2 secret.

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `SecretProvider:HashiCorpVault:Address` | `SecretProvider__HashiCorpVault__Address` | Required | Non-secret | Vault server address. |
| `SecretProvider:HashiCorpVault:MountPoint` | `SecretProvider__HashiCorpVault__MountPoint` | Optional (default `secret`) | Non-secret | KV v2 mount point. |
| `SecretProvider:HashiCorpVault:Path` | `SecretProvider__HashiCorpVault__Path` | Required | Non-secret | Path of the secret under the mount point. |
| `SecretProvider:HashiCorpVault:Field` | `SecretProvider__HashiCorpVault__Field` | Optional (default `key`) | Non-secret | Field in the secret that holds the encryption key. |
| `SecretProvider:HashiCorpVault:AuthMethod` | `SecretProvider__HashiCorpVault__AuthMethod` | Optional (default `Token`) | Non-secret | `Token` or `AppRole`. |
| `SecretProvider:HashiCorpVault:Token` | `SecretProvider__HashiCorpVault__Token` | Required when `AuthMethod` is `Token` | Secret | Vault token. Supply through environment variables only. |
| `SecretProvider:HashiCorpVault:RoleId` | `SecretProvider__HashiCorpVault__RoleId` | Required when `AuthMethod` is `AppRole` | Non-secret | AppRole role ID. |
| `SecretProvider:HashiCorpVault:SecretId` | `SecretProvider__HashiCorpVault__SecretId` | Required when `AuthMethod` is `AppRole` | Secret | AppRole secret ID. Supply through environment variables only. |

## OpenTelemetry

These variables use the standard OpenTelemetry names, so there is no `__` form. They are plain environment variables. The app reads the two variables below through configuration. When the endpoint is set, the OTLP exporter also honors the other standard `OTEL_EXPORTER_OTLP_*` variables (for example `OTEL_EXPORTER_OTLP_PROTOCOL`).

| Key | Environment variable | Required | Secret | Description |
|---|---|---|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | `OTEL_EXPORTER_OTLP_ENDPOINT` | Optional | Non-secret | OTLP collector endpoint. If unset, telemetry is collected in process but nothing is exported. |
| `OTEL_SERVICE_NAME` | `OTEL_SERVICE_NAME` | Optional (default `spms`) | Non-secret | Service name on traces, metrics and logs. |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `OTEL_EXPORTER_OTLP_PROTOCOL` | Optional | Non-secret | Export protocol, for example `grpc` or `http/protobuf`. Handled by the OpenTelemetry exporter, not by SPMS code. |
| `OTEL_EXPORTER_OTLP_HEADERS` | `OTEL_EXPORTER_OTLP_HEADERS` | Optional | Secret when it carries an API key or token | Extra OTLP request headers. Handled by the OpenTelemetry exporter. |

## Example

```text
ConnectionStrings__mongo=<mongodb-connection-string>
AzureAd__TenantId=<tenant-id>
AzureAd__ClientId=<client-id>
AzureAd__ClientSecret=<client-secret>
SecretProvider__Provider=AzureKeyVault
SecretProvider__AzureKeyVault__VaultUri=https://<vault-name>.vault.azure.net/
SecretProvider__AzureKeyVault__SecretName=<secret-name>
OTEL_EXPORTER_OTLP_ENDPOINT=http://<collector-host>:4317
```

See [secret-providers.md](secret-providers.md) for provider setup and permissions.
