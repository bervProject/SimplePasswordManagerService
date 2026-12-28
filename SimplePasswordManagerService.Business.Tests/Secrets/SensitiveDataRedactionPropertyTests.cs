using System.Reflection;
using Amazon.SecretsManager;
using Azure;
using Azure.Security.KeyVault.Secrets;
using FsCheck;
using FsCheck.Xunit;
using SimplePasswordManagerService.Business.Secrets;
using VaultSharp;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class SensitiveDataRedactionPropertyTests
{
  private const string VaultAddress = "https://vault.example.com:8200";

  // Distinctive values so an accidental match with fixed message text is not possible.
  private static Arbitrary<string> SensitiveData() =>
    Gen.Elements([.. "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"])
      .ListOf(16)
      .SelectMany(head => Gen.Elements([.. "abcdefghijklmnopqrstuvwxyz0123456789"]).ListOf(8)
        .Select(tail => "SENS~" + new string([.. head]) + new string([.. tail])))
      .ToArbitrary();

  // Feature: monitoring-docs-integrations, Property 7: Sensitive data never appears in errors or logs
  // Validates: Requirements 7.1, 7.2, 7.3
  [Property(MaxTest = 100)]
  public Property ValidationMessagesDoNotContainSensitiveData()
  {
    return Prop.ForAll(SensitiveData(), secret =>
    {
      var validator = new SecretProviderOptionsValidator();
      var cases = new List<SecretProviderOptions>
      {
        // Unknown provider name that holds a secret by mistake.
        new() { Provider = secret },
        // Token set, required Path blank.
        new()
        {
          Provider = SecretProviderOptions.HashiCorpVaultProvider,
          HashiCorpVault = new HashiCorpVaultOptions
          {
            Address = VaultAddress, Path = " ", AuthMethod = HashiCorpVaultOptions.TokenAuthMethod, Token = secret
          }
        },
        // AppRole secret ID set, RoleId blank.
        new()
        {
          Provider = SecretProviderOptions.HashiCorpVaultProvider,
          HashiCorpVault = new HashiCorpVaultOptions
          {
            Address = "", Path = "spms", AuthMethod = HashiCorpVaultOptions.AppRoleAuthMethod, RoleId = "", SecretId = secret
          }
        },
        // Invalid auth method that holds a secret, with token also set.
        new()
        {
          Provider = SecretProviderOptions.HashiCorpVaultProvider,
          HashiCorpVault = new HashiCorpVaultOptions
          {
            Address = VaultAddress, Path = "spms", AuthMethod = secret, Token = secret, SecretId = secret
          }
        },
      };

      var leaks = new List<string>();
      foreach (var options in cases)
      {
        var result = validator.Validate(null, options);
        var message = string.Join(" ", result.Failures ?? []);
        if (!result.Failed) leaks.Add("validation unexpectedly succeeded");
        if (message.Contains(secret)) leaks.Add($"leak in: {message}");
      }

      return (leaks.Count == 0).Label(string.Join("; ", leaks));
    });
  }

  [Property(MaxTest = 100)]
  public Property ProviderFailureMessagesDoNotContainSensitiveData()
  {
    return Prop.ForAll(SensitiveData(), secret =>
    {
      var sdkError = new InvalidOperationException($"backend rejected credential {secret}");
      var azureOptions = new AzureKeyVaultOptions { VaultUri = "https://example.vault.azure.net/", SecretName = "spms-key" };
      var awsOptions = new AwsSecretsManagerOptions { Region = "ap-southeast-1", SecretId = "spms/key" };

      var tokenVault = VaultOptions(HashiCorpVaultOptions.TokenAuthMethod, token: secret);
      var appRoleVault = VaultOptions(HashiCorpVaultOptions.AppRoleAuthMethod, roleId: "role", secretId: secret);

      var providers = new List<(string Name, ISecretKeyProvider Provider)>
      {
        ("azure-generic", new AzureKeyVaultSecretKeyProvider(azureOptions, new FailingSecretClient(sdkError))),
        ("azure-request-failed",
          new AzureKeyVaultSecretKeyProvider(azureOptions,
            new FailingSecretClient(new RequestFailedException(403, $"forbidden {secret}")))),
        ("aws", new AwsSecretsManagerSecretKeyProvider(awsOptions, Failing<IAmazonSecretsManager>(sdkError))),
        ("vault-token-injected", new HashiCorpVaultSecretKeyProvider(tokenVault, Failing<IVaultClient>(sdkError))),
        ("vault-approle-injected", new HashiCorpVaultSecretKeyProvider(appRoleVault, Failing<IVaultClient>(sdkError))),
        // Configuration errors raised before any client exists, with the secret held in the auth options.
        ("vault-token-no-address", new HashiCorpVaultSecretKeyProvider(
          VaultOptions(HashiCorpVaultOptions.TokenAuthMethod, token: secret, address: ""))),
        ("vault-approle-no-role", new HashiCorpVaultSecretKeyProvider(
          VaultOptions(HashiCorpVaultOptions.AppRoleAuthMethod, roleId: "", secretId: secret))),
        ("vault-token-no-path", new HashiCorpVaultSecretKeyProvider(
          VaultOptions(HashiCorpVaultOptions.TokenAuthMethod, token: secret, path: ""))),
        ("vault-bad-auth-method", new HashiCorpVaultSecretKeyProvider(
          VaultOptions("Unsupported", token: secret, secretId: secret))),
      };

      var leaks = new List<string>();
      foreach (var (name, provider) in providers)
      {
        var ex = Record.Exception(() => provider.GetKeyAsync().GetAwaiter().GetResult());
        if (ex is not SecretProviderException)
        {
          leaks.Add($"{name}: expected SecretProviderException but got {ex?.GetType().Name ?? "none"}");
        }
        else if (ex.Message.Contains(secret))
        {
          leaks.Add($"{name}: leak in '{ex.Message}'");
        }
      }

      return (leaks.Count == 0).Label(string.Join("; ", leaks));
    });
  }

  private static HashiCorpVaultOptions VaultOptions(
    string authMethod, string? token = null, string? roleId = null, string? secretId = null,
    string address = VaultAddress, string path = "spms") =>
    new()
    {
      Address = address, Path = path, AuthMethod = authMethod, Token = token ?? "", RoleId = roleId ?? "", SecretId = secretId ?? ""
    };

  private static T Failing<T>(Exception error) where T : class
  {
    var proxy = DispatchProxy.Create<T, FailingProxy>();
    ((FailingProxy)(object)proxy).Error = error;
    return proxy;
  }

  /// <summary>Returns child proxies for interface-typed members and throws on any Task-returning call.</summary>
  public class FailingProxy : DispatchProxy
  {
    public Exception Error { get; set; } = new InvalidOperationException();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
      var returnType = targetMethod!.ReturnType;
      if (returnType.IsInterface)
      {
        var child = typeof(DispatchProxy).GetMethods()
          .First(m => m.Name == nameof(DispatchProxy.Create) && m.GetGenericArguments().Length == 2)
          .MakeGenericMethod(returnType, typeof(FailingProxy))
          .Invoke(null, null)!;
        ((FailingProxy)child).Error = Error;
        return child;
      }

      if (typeof(Task).IsAssignableFrom(returnType))
      {
        throw Error;
      }

      return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }
  }

  private sealed class FailingSecretClient(Exception error) : SecretClient
  {
    public override Task<Response<KeyVaultSecret>> GetSecretAsync(
      string name, string? version, SecretContentType? outContentType, CancellationToken cancellationToken = default) =>
      throw error;
  }
}
