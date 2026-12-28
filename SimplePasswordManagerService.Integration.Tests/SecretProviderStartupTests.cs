using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;
using SimplePasswordManagerService.Business.Secrets;
namespace SimplePasswordManagerService.Integration.Tests;

public class SecretProviderStartupTests : IClassFixture<WebApplicationFactory<Program>>
{
  private readonly WebApplicationFactory<Program> _factory;

  public SecretProviderStartupTests(WebApplicationFactory<Program> factory)
  {
    _factory = factory;
  }

  private WebApplicationFactory<Program> WithSettings(params (string Key, string Value)[] settings)
  {
    return _factory.WithWebHostBuilder(builder =>
    {
      foreach (var (key, value) in settings)
      {
        builder.UseSetting(key, value);
      }
    });
  }

  // Validates: Requirements 1.1, 1.5, 6.1
  [Fact]
  public void NoProviderSetting_UsesConfigurationProvider()
  {
    var factory = WithSettings(("EncryptSettings:SecretKey", "startup-test-key"));

    var providers = factory.Services.GetServices<ISecretKeyProvider>().ToList();

    var provider = Assert.Single(providers);
    Assert.IsType<ConfigurationSecretKeyProvider>(provider);
  }

  // Validates: Requirements 1.1, 6.1
  [Fact]
  public async Task NoProviderSetting_ResolvesConfiguredKey()
  {
    var factory = WithSettings(("EncryptSettings:SecretKey", "startup-test-key"));

    var key = await factory.Services.GetRequiredService<ISecretKeyProvider>().GetKeyAsync();

    Assert.Equal("startup-test-key", key);
  }

  // Validates: Requirement 1.5
  [Theory]
  [InlineData("Configuration", typeof(ConfigurationSecretKeyProvider))]
  [InlineData("AzureKeyVault", typeof(AzureKeyVaultSecretKeyProvider))]
  [InlineData("AwsSecretsManager", typeof(AwsSecretsManagerSecretKeyProvider))]
  [InlineData("HashiCorpVault", typeof(HashiCorpVaultSecretKeyProvider))]
  public void OnlySelectedProviderIsRegistered(string providerName, Type expectedType)
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?>
      {
        ["SecretProvider:Provider"] = providerName,
        ["EncryptSettings:SecretKey"] = "startup-test-key",
        ["SecretProvider:AzureKeyVault:VaultUri"] = "https://example.vault.azure.net/",
        ["SecretProvider:AzureKeyVault:SecretName"] = "spms-key",
        ["SecretProvider:AwsSecretsManager:Region"] = "ap-southeast-1",
        ["SecretProvider:AwsSecretsManager:SecretId"] = "spms/key",
        ["SecretProvider:HashiCorpVault:Address"] = "http://127.0.0.1:8200",
        ["SecretProvider:HashiCorpVault:Path"] = "spms",
        ["SecretProvider:HashiCorpVault:AuthMethod"] = "Token",
        ["SecretProvider:HashiCorpVault:Token"] = "dummy-token",
      })
      .Build();
    var services = new ServiceCollection();
    services.AddSecretKeyProvider(configuration);
    using var serviceProvider = services.BuildServiceProvider();

    var providers = serviceProvider.GetServices<ISecretKeyProvider>().ToList();

    var provider = Assert.Single(providers);
    Assert.IsType(expectedType, provider);
  }

  // Validates: Requirements 1.6, 6.1
  [Fact]
  public void ConfigurationProviderWithBlankKey_StopsHost()
  {
    var factory = WithSettings(
      ("SecretProvider:Provider", "Configuration"),
      ("EncryptSettings:SecretKey", "   "));

    var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

    Assert.Contains("EncryptSettings:SecretKey", ex.ToString());
  }

  // Validates: Requirements 1.3, 1.6
  [Fact]
  public void UnknownProviderName_StopsHost()
  {
    var factory = WithSettings(
      ("SecretProvider:Provider", "NoSuchProvider"),
      ("EncryptSettings:SecretKey", "startup-test-key"));

    // In the Development environment used by the factory, DI build validation reports the missing
    // ISecretKeyProvider before the options validator runs, so the message is not asserted here.
    Assert.ThrowsAny<Exception>(() => factory.CreateClient());
  }

  // Validates: Requirement 1.6 (no fallback to the Configuration key when the selected provider is invalid)
  [Fact]
  public void SelectedProviderMissingOptions_StopsHostEvenWithConfigurationKeyPresent()
  {
    var factory = WithSettings(
      ("SecretProvider:Provider", "AzureKeyVault"),
      ("EncryptSettings:SecretKey", "startup-test-key"));

    Assert.ThrowsAny<Exception>(() => factory.CreateClient());
  }

  // Validates: Requirement 6.5. Needs MongoDB, as the other credential integration tests do.
  [Fact]
  public void CreateAndReadCredential_DoesNotLogCiphertext()
  {
    var logs = new ConcurrentQueue<string>();
    var factory = WithSettings(("EncryptSettings:SecretKey", "startup-test-key"))
      .WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
      {
        logging.SetMinimumLevel(LogLevel.Trace);
        logging.AddProvider(new CapturingLoggerProvider(logs));
      }));
    const string userId = "startup-log-test-user";
    using var scope = factory.Services.CreateScope();
    var repo = scope.ServiceProvider.GetRequiredService<ICredentialRepo>();

    var created = repo.CreateCredentials(new CredentialsRequest
    {
      Email = "log-check@example.test",
      Password = "log-check-password",
      Description = "log check",
      SiteUrl = "https://example.test"
    }, userId);
    try
    {
      repo.GetCredentialsById(created.Id, userId, decrypt: true);
      repo.GetCredentials(userId);
    }
    finally
    {
      repo.DeleteCredentials(userId, created.Id);
    }

    Assert.False(string.IsNullOrEmpty(created.Email));
    Assert.False(string.IsNullOrEmpty(created.Password));
    foreach (var line in logs)
    {
      Assert.DoesNotContain(created.Email, line);
      Assert.DoesNotContain(created.Password, line);
    }
  }

  private sealed class CapturingLoggerProvider : ILoggerProvider
  {
    private readonly ConcurrentQueue<string> _lines;

    public CapturingLoggerProvider(ConcurrentQueue<string> lines)
    {
      _lines = lines;
    }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(_lines);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger : ILogger
    {
      private readonly ConcurrentQueue<string> _lines;

      public CapturingLogger(ConcurrentQueue<string> lines)
      {
        _lines = lines;
      }

      public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

      public bool IsEnabled(LogLevel logLevel) => true;

      public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
      {
        _lines.Enqueue(formatter(state, exception) + (exception?.ToString() ?? string.Empty));
      }
    }
  }
}
