using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Azure;
using Azure.Security.KeyVault.Secrets;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using SimplePasswordManagerService.Business.Secrets;
using VaultSharp;
using VaultSharp.V1.Commons;
namespace SimplePasswordManagerService.Business.Tests.Secrets;
public class BlankKeyAllProvidersPropertyTests
{
  private const string VaultUri = "https://example.vault.azure.net/";
  private const string AzureSecretName = "spms-encrypt-key";
  private const string AwsRegion = "ap-southeast-1";
  private const string AwsSecretId = "spms/encrypt-key";
  private const string VaultAddress = "https://vault.example.com:8200";
  private const string VaultPath = "spms";
  // null, empty, or whitespace-only strings
  private static Arbitrary<string?> BlankKeys()
  {
    var whitespace = Gen.Elements(' ', '\t', '\r', '\n', '\u00A0', '\u2003')
      .ArrayOf()
      .Select(chars => (string?)new string(chars));
    return Gen.OneOf(Gen.Constant<string?>(null), Gen.Constant<string?>(string.Empty), whitespace)
      .ToArbitrary();
  }
  private static string GetMessage(ISecretKeyProvider provider)
  {
    var ex = Assert.Throws<SecretProviderException>(() => provider.GetKeyAsync().GetAwaiter().GetResult());
    return ex.Message;
  }
  // Feature: monitoring-docs-integrations, Property 4: Blank keys are rejected by every provider
  // Validates: Requirements 2.2
  [Property(MaxTest = 100)]
  public Property ConfigurationProviderRejectsBlankKey()
  {
    return Prop.ForAll(BlankKeys(), blank =>
    {
      var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
          [ConfigurationSecretKeyProvider.SettingName] = blank
        })
        .Build();
      var message = GetMessage(new ConfigurationSecretKeyProvider(configuration));
      return message.Contains(ConfigurationSecretKeyProvider.SettingName).Label(message);
    });
  }
  // Feature: monitoring-docs-integrations, Property 4: Blank keys are rejected by every provider
  // Validates: Requirements 3.4
  [Property(MaxTest = 100)]
  public Property AzureProviderRejectsBlankKey()
  {
    return Prop.ForAll(BlankKeys(), blank =>
    {
      var client = Substitute.For<SecretClient>();
      var secret = SecretModelFactory.KeyVaultSecret(new SecretProperties(AzureSecretName), blank!);
      client.GetSecretAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
        .Returns(Task.FromResult(Response.FromValue(secret, Substitute.For<Response>())));
      var provider = new AzureKeyVaultSecretKeyProvider(
        new AzureKeyVaultOptions { VaultUri = VaultUri, SecretName = AzureSecretName }, client);
      var message = GetMessage(provider);
      return (message.Contains(AzureSecretName) && message.Contains(VaultUri)).Label(message);
    });
  }
  // Feature: monitoring-docs-integrations, Property 4: Blank keys are rejected by every provider
  // Validates: Requirements 4.4
  [Property(MaxTest = 100)]
  public Property AwsProviderRejectsBlankKey()
  {
    return Prop.ForAll(BlankKeys(), blank =>
    {
      var client = Substitute.For<IAmazonSecretsManager>();
      client.GetSecretValueAsync(Arg.Any<GetSecretValueRequest>(), Arg.Any<CancellationToken>())
        .Returns(Task.FromResult(new GetSecretValueResponse { SecretString = blank }));
      var provider = new AwsSecretsManagerSecretKeyProvider(
        new AwsSecretsManagerOptions { Region = AwsRegion, SecretId = AwsSecretId }, client);
      var message = GetMessage(provider);
      return (message.Contains(AwsSecretId) && message.Contains(AwsRegion)).Label(message);
    });
  }
  // Feature: monitoring-docs-integrations, Property 4: Blank keys are rejected by every provider
  // Validates: Requirements 5.7
  [Property(MaxTest = 100)]
  public Property VaultProviderRejectsBlankKey()
  {
    return Prop.ForAll(BlankKeys(), blank =>
    {
      var client = Substitute.For<IVaultClient>();
      var data = new Dictionary<string, object> { ["key"] = blank! };
      var secret = new Secret<SecretData> { Data = new SecretData { Data = data } };
      client.V1.Secrets.KeyValue.V2
        .ReadSecretAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<string>(), Arg.Any<string>())
        .Returns(Task.FromResult(secret));
      var provider = new HashiCorpVaultSecretKeyProvider(
        new HashiCorpVaultOptions { Address = VaultAddress, Path = VaultPath }, client);
      var message = GetMessage(provider);
      return (message.Contains(VaultAddress) && message.Contains(VaultPath)).Label(message);
    });
  }
}
