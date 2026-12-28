using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SimplePasswordManagerService.Business.Secrets;
using VaultSharp;
using VaultSharp.V1.Commons;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class HashiCorpVaultSecretKeyProviderTests
{
  // Nothing listens here, so real client creation fails fast without leaving the machine.
  private const string UnreachableAddress = "http://127.0.0.1:1";

  private static HashiCorpVaultOptions Options() => new()
  {
    Address = "https://vault.example.com:8200",
    Path = "spms"
  };

  private static Secret<SecretData> SecretWith(string field, object? value) => new()
  {
    Data = new SecretData { Data = new Dictionary<string, object> { [field] = value! } }
  };

  private static IVaultClient ClientReturning(Secret<SecretData> secret)
  {
    var client = Substitute.For<IVaultClient>();
    client.V1.Secrets.KeyValue.V2
      .ReadSecretAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<string>(), Arg.Any<string>())
      .Returns(Task.FromResult(secret));
    return client;
  }

  [Fact]
  public async Task GetKeyAsync_Success_ReturnsFieldValue()
  {
    var options = Options();
    options.MountPoint = "kv";
    options.Field = "encryptKey";
    var client = ClientReturning(SecretWith("encryptKey", "the-key-value"));

    var provider = new HashiCorpVaultSecretKeyProvider(options, client);

    Assert.Equal("the-key-value", await provider.GetKeyAsync());
    await client.V1.Secrets.KeyValue.V2.Received(1)
      .ReadSecretAsync("spms", Arg.Any<int?>(), "kv", Arg.Any<string>());
  }

  [Fact]
  public void Options_DefaultMountPointIsSecretAndFieldIsKey()
  {
    var options = new HashiCorpVaultOptions();

    Assert.Equal("secret", options.MountPoint);
    Assert.Equal("key", options.Field);
  }

  [Fact]
  public async Task GetKeyAsync_DefaultOptions_ReadsMountSecretAndFieldKey()
  {
    var client = ClientReturning(SecretWith("key", "default-field-value"));

    var provider = new HashiCorpVaultSecretKeyProvider(Options(), client);

    Assert.Equal("default-field-value", await provider.GetKeyAsync());
    await client.V1.Secrets.KeyValue.V2.Received(1)
      .ReadSecretAsync("spms", Arg.Any<int?>(), "secret", Arg.Any<string>());
  }

  [Fact]
  public async Task GetKeyAsync_BlankMountPointAndField_FallBackToDefaults()
  {
    var options = Options();
    options.MountPoint = " ";
    options.Field = "";
    var client = ClientReturning(SecretWith("key", "fallback-value"));

    var provider = new HashiCorpVaultSecretKeyProvider(options, client);

    Assert.Equal("fallback-value", await provider.GetKeyAsync());
    await client.V1.Secrets.KeyValue.V2.Received(1)
      .ReadSecretAsync("spms", Arg.Any<int?>(), "secret", Arg.Any<string>());
  }

  [Fact]
  public async Task GetKeyAsync_SdkError_WrapsWithAddressMountAndPath()
  {
    var client = Substitute.For<IVaultClient>();
    client.V1.Secrets.KeyValue.V2
      .ReadSecretAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<string>(), Arg.Any<string>())
      .ThrowsAsync(new HttpRequestException("connection refused"));

    var provider = new HashiCorpVaultSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("https://vault.example.com:8200", ex.Message);
    Assert.Contains("secret", ex.Message);
    Assert.Contains("spms", ex.Message);
    Assert.IsType<HttpRequestException>(ex.InnerException);
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  public async Task GetKeyAsync_BlankValue_Throws(string value)
  {
    var client = ClientReturning(SecretWith("key", value));

    var provider = new HashiCorpVaultSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("spms", ex.Message);
    // The blank-value rejection, not a wrapped SDK failure.
    Assert.Contains("missing, empty, or whitespace", ex.Message);
    Assert.Null(ex.InnerException);
  }

  [Fact]
  public async Task GetKeyAsync_MissingField_Throws()
  {
    var client = ClientReturning(SecretWith("other", "value"));

    var provider = new HashiCorpVaultSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("'key'", ex.Message);
  }

  // Auth methods: with no injected client the provider builds a real VaultClient from the options.

  [Fact]
  public async Task TokenAuth_WithoutToken_Throws()
  {
    var options = Options();
    options.AuthMethod = HashiCorpVaultOptions.TokenAuthMethod;
    options.Token = " ";

    var provider = new HashiCorpVaultSecretKeyProvider(options);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("Token", ex.Message);
  }

  [Theory]
  [InlineData(null, "secret-id-value")]
  [InlineData("role-id-value", null)]
  [InlineData("", "secret-id-value")]
  public async Task AppRoleAuth_MissingRoleIdOrSecretId_Throws(string? roleId, string? secretId)
  {
    var options = Options();
    options.AuthMethod = HashiCorpVaultOptions.AppRoleAuthMethod;
    options.RoleId = roleId;
    options.SecretId = secretId;

    var provider = new HashiCorpVaultSecretKeyProvider(options);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("AppRole", ex.Message);
    Assert.DoesNotContain("secret-id-value", ex.Message);
  }

  [Fact]
  public async Task UnsupportedAuthMethod_Throws()
  {
    var options = Options();
    options.AuthMethod = "Kerberos";

    var provider = new HashiCorpVaultSecretKeyProvider(options);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("Kerberos", ex.Message);
  }

  [Theory]
  [InlineData("Token")]
  [InlineData("token")]
  [InlineData("AppRole")]
  [InlineData("approle")]
  public async Task ValidAuthConfiguration_BuildsClient_AndFailsOnlyAtNetwork_WithoutLeakingCredentials(string authMethod)
  {
    var options = Options();
    options.Address = UnreachableAddress;
    options.AuthMethod = authMethod;
    options.Token = "tok-sensitive-123";
    options.RoleId = "role-sensitive-456";
    options.SecretId = "sid-sensitive-789";

    var provider = new HashiCorpVaultSecretKeyProvider(options);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains("Failed to read", ex.Message);
    Assert.DoesNotContain("tok-sensitive-123", ex.Message);
    Assert.DoesNotContain("role-sensitive-456", ex.Message);
    Assert.DoesNotContain("sid-sensitive-789", ex.Message);
  }
}
