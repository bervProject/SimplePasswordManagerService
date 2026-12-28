using FsCheck;
using FsCheck.Xunit;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class SecretProviderOptionsValidatorPropertyTests
{
  private static readonly string[] ValidNames =
    ["Configuration", "AzureKeyVault", "AwsSecretsManager", "HashiCorpVault"];

  // Feature: monitoring-docs-integrations, Property 1: Unknown provider names are rejected
  // Validates: Requirements 1.3
  [Property(MaxTest = 100)]
  public Property UnknownProviderNamesAreRejected()
  {
    var unknownNames = Arb.Default.String()
      .Filter(s => !ValidNames.Contains(s));

    return Prop.ForAll(unknownNames, name =>
    {
      var options = new SecretProviderOptions { Provider = name! };

      var result = new SecretProviderOptionsValidator().Validate(null, options);

      var message = string.Join(" ", result.Failures ?? []);
      return (result.Failed && ValidNames.All(message.Contains))
        .Label($"Provider='{name}', Failed={result.Failed}, Message='{message}'");
    });
  }
}
