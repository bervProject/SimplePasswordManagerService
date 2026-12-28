using Microsoft.Extensions.Configuration;

namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Reads the encryption key from the <c>EncryptSettings:SecretKey</c> configuration setting.
/// </summary>
public class ConfigurationSecretKeyProvider : CachingSecretKeyProvider
{
  public const string SettingName = "EncryptSettings:SecretKey";

  private readonly IConfiguration _configuration;

  public ConfigurationSecretKeyProvider(IConfiguration configuration)
  {
    _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
  }

  protected override string SourceDescription => $"Configuration setting '{SettingName}'";

  protected override Task<string?> FetchKeyAsync(CancellationToken cancellationToken)
  {
    return Task.FromResult(_configuration[SettingName]);
  }
}
