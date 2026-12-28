namespace SimplePasswordManagerService.Business.Secrets;

public class SecretProviderOptions
{
  public const string SectionName = "SecretProvider";

  public const string ConfigurationProvider = "Configuration";
  public const string AzureKeyVaultProvider = "AzureKeyVault";
  public const string AwsSecretsManagerProvider = "AwsSecretsManager";
  public const string HashiCorpVaultProvider = "HashiCorpVault";

  /// <summary>
  /// Valid values for <see cref="Provider"/>.
  /// </summary>
  public static readonly IReadOnlyList<string> ValidProviders = new[]
  {
    ConfigurationProvider,
    AzureKeyVaultProvider,
    AwsSecretsManagerProvider,
    HashiCorpVaultProvider
  };

  /// <summary>
  /// Configuration | AzureKeyVault | AwsSecretsManager | HashiCorpVault
  /// </summary>
  public string Provider { get; set; } = ConfigurationProvider;

  public AzureKeyVaultOptions AzureKeyVault { get; set; } = new();

  public AwsSecretsManagerOptions AwsSecretsManager { get; set; } = new();

  public HashiCorpVaultOptions HashiCorpVault { get; set; } = new();
}

public class AzureKeyVaultOptions
{
  public string? VaultUri { get; set; }

  public string? SecretName { get; set; }
}

public class AwsSecretsManagerOptions
{
  public string? Region { get; set; }

  public string? SecretId { get; set; }
}

public class HashiCorpVaultOptions
{
  public const string TokenAuthMethod = "Token";
  public const string AppRoleAuthMethod = "AppRole";

  public string? Address { get; set; }

  public string MountPoint { get; set; } = "secret";

  public string? Path { get; set; }

  public string Field { get; set; } = "key";

  /// <summary>
  /// Token | AppRole
  /// </summary>
  public string AuthMethod { get; set; } = TokenAuthMethod;

  /// <summary>
  /// Secret. Supply through environment variables only.
  /// </summary>
  public string? Token { get; set; }

  public string? RoleId { get; set; }

  /// <summary>
  /// Secret. Supply through environment variables only.
  /// </summary>
  public string? SecretId { get; set; }
}
