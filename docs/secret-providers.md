# Secret providers

SPMS reads its encryption key through one secret provider, selected at startup with `SecretProvider:Provider`. Only the selected provider is registered. An unknown name or a missing required option stops the host at startup, and the error names the option but never its value.

| `SecretProvider:Provider` | Source of the key |
|---|---|
| `Configuration` (default) | `EncryptSettings:SecretKey` setting |
| `AzureKeyVault` | Azure Key Vault secret |
| `AwsSecretsManager` | AWS Secrets Manager secret (`SecretString`) |
| `HashiCorpVault` | HashiCorp Vault KV v2 secret field |

Set options as environment variables with `__` as the separator, for example `SecretProvider__Provider=AzureKeyVault`. Do not commit values. Replace every `<placeholder>` below with your own value.

## Configuration

No extra permissions. The key comes from `EncryptSettings:SecretKey`.

```
SecretProvider__Provider=Configuration
EncryptSettings__SecretKey=<your-key>
```

Supply the key through an environment variable or a secret store of your host, not through `appsettings.json` in source control.

## Azure Key Vault

Options:

| Option | Required | Description |
|---|---|---|
| `SecretProvider:AzureKeyVault:VaultUri` | yes | Vault URI, for example `https://<vault-name>.vault.azure.net/` |
| `SecretProvider:AzureKeyVault:SecretName` | yes | Name of the secret that holds the key |

```
SecretProvider__Provider=AzureKeyVault
SecretProvider__AzureKeyVault__VaultUri=https://<vault-name>.vault.azure.net/
SecretProvider__AzureKeyVault__SecretName=<secret-name>
```

Authentication uses `DefaultAzureCredential` (managed identity, environment variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_CLIENT_SECRET`, Azure CLI sign-in, and so on).

Required permission: the identity needs the **get** permission on **secrets** only.

- Vault with Azure RBAC: assign the `Key Vault Secrets User` role on the vault or on the single secret.
- Vault with access policies: grant secret permission `Get`. No `List`, `Set`, or `Delete` is needed.

## AWS Secrets Manager

Options:

| Option | Required | Description |
|---|---|---|
| `SecretProvider:AwsSecretsManager:Region` | yes | AWS region, for example `eu-west-1` |
| `SecretProvider:AwsSecretsManager:SecretId` | yes | Secret name or ARN |

```
SecretProvider__Provider=AwsSecretsManager
SecretProvider__AwsSecretsManager__Region=<region>
SecretProvider__AwsSecretsManager__SecretId=<secret-name-or-arn>
```

Authentication uses the AWS default credential chain (IAM role, environment variables, shared profile). The key is read from the secret's `SecretString`; store the key itself as the plain-text value.

Required permission: `secretsmanager:GetSecretValue` on the secret.

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": "secretsmanager:GetSecretValue",
      "Resource": "arn:aws:secretsmanager:<region>:<account-id>:secret:<secret-name>-*"
    }
  ]
}
```

If the secret is encrypted with a customer managed KMS key, the role also needs `kms:Decrypt` on that key.

## HashiCorp Vault

The provider reads one field of a KV **version 2** secret.

Options:

| Option | Required | Default | Description |
|---|---|---|---|
| `SecretProvider:HashiCorpVault:Address` | yes | | Vault address, for example `https://vault.example.com:8200` |
| `SecretProvider:HashiCorpVault:MountPoint` | no | `secret` | KV v2 mount point |
| `SecretProvider:HashiCorpVault:Path` | yes | | Secret path under the mount, without the `data/` segment |
| `SecretProvider:HashiCorpVault:Field` | no | `key` | Field in the secret that holds the key |
| `SecretProvider:HashiCorpVault:AuthMethod` | no | `Token` | `Token` or `AppRole` |
| `SecretProvider:HashiCorpVault:Token` | with `Token` | | Vault token (secret) |
| `SecretProvider:HashiCorpVault:RoleId` | with `AppRole` | | AppRole role ID |
| `SecretProvider:HashiCorpVault:SecretId` | with `AppRole` | | AppRole secret ID (secret) |

Required policy: read on the KV v2 data path. With the default mount `secret` and path `spms/encryption`:

```hcl
path "secret/data/spms/encryption" {
  capabilities = ["read"]
}
```

Note that KV v2 policies use `<mount>/data/<path>`, while the `Path` option does not include `data/`.

### Token authentication

```
SecretProvider__Provider=HashiCorpVault
SecretProvider__HashiCorpVault__Address=<vault-address>
SecretProvider__HashiCorpVault__Path=<secret-path>
SecretProvider__HashiCorpVault__AuthMethod=Token
SecretProvider__HashiCorpVault__Token=<vault-token>
```

Create a token that carries the policy above (`vault token create -policy=spms-read`). Pass the token through an environment variable only.

### AppRole authentication

```
SecretProvider__Provider=HashiCorpVault
SecretProvider__HashiCorpVault__Address=<vault-address>
SecretProvider__HashiCorpVault__Path=<secret-path>
SecretProvider__HashiCorpVault__AuthMethod=AppRole
SecretProvider__HashiCorpVault__RoleId=<role-id>
SecretProvider__HashiCorpVault__SecretId=<secret-id>
```

Enable the AppRole auth method, create a role with the `spms-read` policy, and give the application its role ID and secret ID. The secret ID is a secret: pass it through an environment variable only.

## Key rotation

The key encrypts stored credentials, so changing the key value makes existing data unreadable. Existing data stays readable only if the key value is the same.

- Moving a key between providers (for example from `Configuration` to Azure Key Vault) is safe only when the new secret holds exactly the same value as the old key.
- Creating a new secret version or a new key with a different value is not supported without re-encrypting the stored credentials first. SPMS does not re-encrypt data for you.
- Keep a backup of the current key in a secure store before you change providers or secret versions.
- The provider caches the key after the first read. Restart the app after you change the secret value or its location.
