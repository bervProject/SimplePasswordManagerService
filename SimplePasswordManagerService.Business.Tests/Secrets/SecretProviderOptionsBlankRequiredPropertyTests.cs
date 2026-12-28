using FsCheck;
using FsCheck.Xunit;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class SecretProviderOptionsBlankRequiredPropertyTests
{
  private sealed record Case(string Label, string OptionName, Func<string?, SecretProviderOptions> Build);

  private static SecretProviderOptions Vault(string authMethod, Action<HashiCorpVaultOptions> mutate)
  {
    var vault = new HashiCorpVaultOptions
    {
      Address = "https://vault.example.com:8200",
      Path = "spms",
      AuthMethod = authMethod,
      Token = "token-value",
      RoleId = "role-value",
      SecretId = "secret-id-value"
    };
    mutate(vault);
    return new SecretProviderOptions
    {
      Provider = SecretProviderOptions.HashiCorpVaultProvider,
      HashiCorpVault = vault
    };
  }

  private static SecretProviderOptions Azure(Action<AzureKeyVaultOptions> mutate)
  {
    var azure = new AzureKeyVaultOptions { VaultUri = "https://example.vault.azure.net/", SecretName = "spms-key" };
    mutate(azure);
    return new SecretProviderOptions { Provider = SecretProviderOptions.AzureKeyVaultProvider, AzureKeyVault = azure };
  }

  private static SecretProviderOptions Aws(Action<AwsSecretsManagerOptions> mutate)
  {
    var aws = new AwsSecretsManagerOptions { Region = "ap-southeast-1", SecretId = "spms/key" };
    mutate(aws);
    return new SecretProviderOptions { Provider = SecretProviderOptions.AwsSecretsManagerProvider, AwsSecretsManager = aws };
  }

  private static readonly Case[] Cases =
  [
    new("AzureKeyVault", "VaultUri", v => Azure(o => o.VaultUri = v)),
    new("AzureKeyVault", "SecretName", v => Azure(o => o.SecretName = v)),
    new("AwsSecretsManager", "Region", v => Aws(o => o.Region = v)),
    new("AwsSecretsManager", "SecretId", v => Aws(o => o.SecretId = v)),
    new("HashiCorpVault", "Address", v => Vault("Token", o => o.Address = v)),
    new("HashiCorpVault", "Path", v => Vault("Token", o => o.Path = v)),
    new("HashiCorpVault (Token)", "Token", v => Vault("Token", o => o.Token = v)),
    new("HashiCorpVault (AppRole)", "RoleId", v => Vault("AppRole", o => o.RoleId = v)),
    new("HashiCorpVault (AppRole)", "SecretId", v => Vault("AppRole", o => o.SecretId = v))
  ];

  private static readonly Gen<string?> BlankValues = Gen.OneOf(
    Gen.Constant<string?>(null),
    Gen.Constant<string?>(string.Empty),
    Gen.Elements(' ', '\t', '\r', '\n', '\u00A0', '\u2003')
      .ArrayOf()
      .Select(chars => (string?)new string(chars)));

  // Feature: monitoring-docs-integrations, Property 2: Blank required options are rejected
  // Validates: Requirements 1.4
  [Property(MaxTest = 100)]
  public Property BlankRequiredOptionsAreRejectedAndNamed()
  {
    var inputs = Gen.Elements(Cases).SelectMany(c => BlankValues.Select(v => (Case: c, Value: v)));

    return Prop.ForAll(Arb.From(inputs), input =>
    {
      var options = input.Case.Build(input.Value);

      var result = new SecretProviderOptionsValidator().Validate(null, options);

      var message = string.Join(" ", result.Failures ?? []);
      return (result.Failed && message.Contains(input.Case.OptionName))
        .Label($"{input.Case.Label}.{input.Case.OptionName}, Failed={result.Failed}, Message='{message}'");
    });
  }
}
