using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class AwsSecretsManagerSecretKeyProviderTests
{
  private const string Region = "ap-southeast-1";
  private const string SecretId = "spms/encrypt-key";

  private static AwsSecretsManagerOptions Options() => new() { Region = Region, SecretId = SecretId };

  [Fact]
  public async Task GetKeyAsync_ReturnsSecretString_AndRequestsConfiguredSecretId()
  {
    var client = Substitute.For<IAmazonSecretsManager>();
    client.GetSecretValueAsync(Arg.Any<GetSecretValueRequest>(), Arg.Any<CancellationToken>())
      .Returns(new GetSecretValueResponse { SecretString = "the-key-value" });

    var provider = new AwsSecretsManagerSecretKeyProvider(Options(), client);

    Assert.Equal("the-key-value", await provider.GetKeyAsync());
    await client.Received(1).GetSecretValueAsync(
      Arg.Is<GetSecretValueRequest>(r => r.SecretId == SecretId), Arg.Any<CancellationToken>());
  }

  [Fact]
  public async Task GetKeyAsync_SdkError_WrapsWithRegionAndSecretId()
  {
    var client = Substitute.For<IAmazonSecretsManager>();
    client.GetSecretValueAsync(Arg.Any<GetSecretValueRequest>(), Arg.Any<CancellationToken>())
      .ThrowsAsync(new ResourceNotFoundException("not found"));

    var provider = new AwsSecretsManagerSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains(Region, ex.Message);
    Assert.Contains(SecretId, ex.Message);
    Assert.IsType<ResourceNotFoundException>(ex.InnerException);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public async Task GetKeyAsync_BlankSecretString_Throws(string? value)
  {
    var client = Substitute.For<IAmazonSecretsManager>();
    client.GetSecretValueAsync(Arg.Any<GetSecretValueRequest>(), Arg.Any<CancellationToken>())
      .Returns(new GetSecretValueResponse { SecretString = value });

    var provider = new AwsSecretsManagerSecretKeyProvider(Options(), client);

    var ex = await Assert.ThrowsAsync<SecretProviderException>(() => provider.GetKeyAsync());
    Assert.Contains(SecretId, ex.Message);
  }
}
