using FsCheck;
using FsCheck.Xunit;
using Microsoft.Extensions.Configuration;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class ConfigurationSecretKeyProviderPropertyTests
{
  // Feature: monitoring-docs-integrations, Property 3: Configuration provider returns the configured key
  // Validates: Requirements 2.1
  [Property(MaxTest = 100)]
  public Property ReturnsConfiguredKeyExactly()
  {
    var nonBlankKeys = Arb.Default.String()
      .Filter(s => !string.IsNullOrWhiteSpace(s));

    return Prop.ForAll(nonBlankKeys, key =>
    {
      var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
          [ConfigurationSecretKeyProvider.SettingName] = key
        })
        .Build();
      var provider = new ConfigurationSecretKeyProvider(configuration);

      var result = provider.GetKeyAsync().GetAwaiter().GetResult();

      return (result == key).Label($"Expected '{key}', got '{result}'");
    });
  }
}
