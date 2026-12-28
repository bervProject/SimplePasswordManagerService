using Amazon;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
namespace SimplePasswordManagerService.Business.Secrets;
/// <summary>
/// Reads the encryption key from AWS Secrets Manager (<c>SecretString</c>).
/// Authenticates through the AWS default credential chain (IAM role, environment, profile).
/// </summary>
public class AwsSecretsManagerSecretKeyProvider : CachingSecretKeyProvider
{
  private readonly IAmazonSecretsManager _client;
  private readonly string _region;
  private readonly string _secretId;
  /// <summary>
  /// Creates a client for <see cref="AwsSecretsManagerOptions.Region"/> using the default credential chain.
  /// </summary>
  public AwsSecretsManagerSecretKeyProvider(AwsSecretsManagerOptions options)
    : this(options, null)
  {
  }
  /// <summary>
  /// Uses the supplied client when not null (for tests). Otherwise creates one from the Region option.
  /// </summary>
  public AwsSecretsManagerSecretKeyProvider(AwsSecretsManagerOptions options, IAmazonSecretsManager? client)
  {
    ArgumentNullException.ThrowIfNull(options);
    _region = options.Region?.Trim() ?? string.Empty;
    _secretId = options.SecretId?.Trim() ?? string.Empty;
    if (_secretId.Length == 0)
    {
      throw new SecretProviderException("AWS Secrets Manager option 'SecretProvider:AwsSecretsManager:SecretId' is missing or blank.");
    }
    if (client is null)
    {
      if (_region.Length == 0)
      {
        throw new SecretProviderException("AWS Secrets Manager option 'SecretProvider:AwsSecretsManager:Region' is missing or blank.");
      }
      try
      {
        client = new AmazonSecretsManagerClient(RegionEndpoint.GetBySystemName(_region));
      }
      catch (Exception ex)
      {
        throw new SecretProviderException($"Could not create AWS Secrets Manager client for region '{_region}' and secret '{_secretId}'.", ex);
      }
    }
    _client = client;
  }
  protected override string SourceDescription =>
    $"AWS Secrets Manager secret '{_secretId}' in region '{_region}'";
  protected override async Task<string?> FetchKeyAsync(CancellationToken cancellationToken)
  {
    try
    {
      var response = await _client.GetSecretValueAsync(
        new GetSecretValueRequest { SecretId = _secretId }, cancellationToken).ConfigureAwait(false);
      return response.SecretString;
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      // The message names only the region and secret ID. The SDK message is not copied, to keep values out.
      throw new SecretProviderException(
        $"Failed to read {SourceDescription} ({ex.GetType().Name}).", ex);
    }
  }
}
