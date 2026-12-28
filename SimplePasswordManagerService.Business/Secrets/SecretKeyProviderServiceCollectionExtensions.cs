using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
namespace SimplePasswordManagerService.Business.Secrets;
public static class SecretKeyProviderServiceCollectionExtensions
{
  /// <summary>
  /// Binds and validates <see cref="SecretProviderOptions"/> on start, and registers only the selected
  /// <see cref="ISecretKeyProvider"/> as a singleton. An unknown provider name registers nothing,
  /// because <see cref="SecretProviderOptionsValidator"/> fails the host start with the valid names.
  /// </summary>
  public static IServiceCollection AddSecretKeyProvider(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);
    var section = configuration.GetSection(SecretProviderOptions.SectionName);
    services.AddOptions<SecretProviderOptions>()
      .Bind(section)
      .ValidateOnStart();
    services.TryAddEnumerable(
      ServiceDescriptor.Singleton<IValidateOptions<SecretProviderOptions>, SecretProviderOptionsValidator>());
    var selected = new SecretProviderOptions();
    section.Bind(selected);
    switch (selected.Provider)
    {
      case SecretProviderOptions.ConfigurationProvider:
        services.AddSingleton<ISecretKeyProvider>(_ => new ConfigurationSecretKeyProvider(configuration));
        break;
      case SecretProviderOptions.AzureKeyVaultProvider:
        services.AddSingleton<ISecretKeyProvider>(sp =>
          new AzureKeyVaultSecretKeyProvider(sp.GetRequiredService<IOptions<SecretProviderOptions>>().Value.AzureKeyVault));
        break;
      case SecretProviderOptions.AwsSecretsManagerProvider:
        services.AddSingleton<ISecretKeyProvider>(sp =>
          new AwsSecretsManagerSecretKeyProvider(sp.GetRequiredService<IOptions<SecretProviderOptions>>().Value.AwsSecretsManager));
        break;
      case SecretProviderOptions.HashiCorpVaultProvider:
        services.AddSingleton<ISecretKeyProvider>(sp =>
          new HashiCorpVaultSecretKeyProvider(sp.GetRequiredService<IOptions<SecretProviderOptions>>().Value.HashiCorpVault));
        break;
    }
    return services;
  }
}
