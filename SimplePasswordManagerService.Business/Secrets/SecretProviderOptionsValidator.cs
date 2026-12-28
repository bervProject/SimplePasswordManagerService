using Microsoft.Extensions.Options;

namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Validates <see cref="SecretProviderOptions"/>. Messages name options but never include option values.
/// </summary>
public class SecretProviderOptionsValidator : IValidateOptions<SecretProviderOptions>
{
  public ValidateOptionsResult Validate(string? name, SecretProviderOptions options)
  {
    if (options is null)
    {
      return ValidateOptionsResult.Fail($"{SecretProviderOptions.SectionName} options are missing.");
    }

    var failures = new List<string>();

    switch (options.Provider)
    {
      case SecretProviderOptions.ConfigurationProvider:
        break;
      case SecretProviderOptions.AzureKeyVaultProvider:
        var azure = options.AzureKeyVault ?? new AzureKeyVaultOptions();
        Require(failures, SecretProviderOptions.AzureKeyVaultProvider, nameof(azure.VaultUri), azure.VaultUri);
        Require(failures, SecretProviderOptions.AzureKeyVaultProvider, nameof(azure.SecretName), azure.SecretName);
        break;
      case SecretProviderOptions.AwsSecretsManagerProvider:
        var aws = options.AwsSecretsManager ?? new AwsSecretsManagerOptions();
        Require(failures, SecretProviderOptions.AwsSecretsManagerProvider, nameof(aws.Region), aws.Region);
        Require(failures, SecretProviderOptions.AwsSecretsManagerProvider, nameof(aws.SecretId), aws.SecretId);
        break;
      case SecretProviderOptions.HashiCorpVaultProvider:
        ValidateVault(failures, options.HashiCorpVault ?? new HashiCorpVaultOptions());
        break;
      default:
        // The configured value is not echoed, in case a secret was put in the wrong setting.
        failures.Add(
          $"{SecretProviderOptions.SectionName}:{nameof(options.Provider)} is not a valid provider name. " +
          $"Valid names: {string.Join(", ", SecretProviderOptions.ValidProviders)}.");
        break;
    }

    return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
  }

  private static void ValidateVault(List<string> failures, HashiCorpVaultOptions vault)
  {
    const string provider = SecretProviderOptions.HashiCorpVaultProvider;
    Require(failures, provider, nameof(vault.Address), vault.Address);
    Require(failures, provider, nameof(vault.Path), vault.Path);

    switch (vault.AuthMethod)
    {
      case HashiCorpVaultOptions.TokenAuthMethod:
        Require(failures, provider, nameof(vault.Token), vault.Token);
        break;
      case HashiCorpVaultOptions.AppRoleAuthMethod:
        Require(failures, provider, nameof(vault.RoleId), vault.RoleId);
        Require(failures, provider, nameof(vault.SecretId), vault.SecretId);
        break;
      default:
        failures.Add(
          $"{SecretProviderOptions.SectionName}:{provider}:{nameof(vault.AuthMethod)} is not valid. " +
          $"Valid values: {HashiCorpVaultOptions.TokenAuthMethod}, {HashiCorpVaultOptions.AppRoleAuthMethod}.");
        break;
    }
  }

  private static void Require(List<string> failures, string provider, string optionName, string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      failures.Add($"{SecretProviderOptions.SectionName}:{provider}:{optionName} is required for the {provider} provider.");
    }
  }
}
