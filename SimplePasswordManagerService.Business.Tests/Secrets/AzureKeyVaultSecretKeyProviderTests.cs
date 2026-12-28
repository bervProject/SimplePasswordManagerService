using Azure;
using Azure.Security.KeyVault.Secrets;
using NSubstitute;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class AzureKeyVaultSecretKeyProviderTests
{
  private const string VaultUri = "https://example.vault.azure.net/";
  private const string SecretName = "spms-encrypt-key";

  private static AzureKeyVaultOptions Options() => new() { VaultUri = VaultUri, SecretName = SecretName };

  private static Response<KeyVaultSecret> SecretResponse(string? value)
  {
    var secret = SecretModelFactory.KeyVaultSecret(new SecretProperties(SecretName), value);
    return Response.FromValue(secret, Substitute.For<Response>());
  }

  // In SDK 4.12 the provider's call binds to the overload that takes outContentType, so override that one.
  private sealed class StubSecretClient(Func<Task<Response<KeyVaultSecret>>> handler) : SecretClient
  {
    public override Task<Response<KeyVaultSecret>> GetSecretAsync(
      string name, string? version, SecretContentType? outContentType, CancellationToken cancellationToken = default) => handler();
  }

  [Fact]
  public async Task GetKeyAsync_ReturnsSecretValue()
  {
    var client = new StubSecretClient(() => Task.FromResult(SecretResponse("the-key-value")));
    var provider = new AzureKeyVaultSecretKeyProvider(Options(), client);

    Assert.Equal("the-key-value", await provider.GetKeyAsync());
  }

  [Fact]
  public async Task GetKeyAsync_SdkError_WrapsWithVaultAndSecretName()
  {
    var client = new StubSecretClient(() => throw new RequestFailedException(403, "forbidden", "Forbidden", null));
    var provider = new AzureKeyVaultSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains(VaultUri, ex.Message);
    Assert.Contains(SecretName, ex.Message);
    Assert.IsType<RequestFailedException>(ex.InnerException);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public async Task GetKeyAsync_BlankValue_Throws(string? value)
  {
    var client = new StubSecretClient(() => Task.FromResult(SecretResponse(value)));
    var provider = new AzureKeyVaultSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains(SecretName, ex.Message);
    // The blank-value rejection, not a wrapped SDK failure.
    Assert.Contains("missing, empty, or whitespace", ex.Message);
    Assert.Null(ex.InnerException);
  }
}