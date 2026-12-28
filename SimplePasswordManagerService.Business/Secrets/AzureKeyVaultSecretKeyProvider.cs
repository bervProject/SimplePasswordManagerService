using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Reads the encryption key from Azure Key Vault using <see cref="DefaultAzureCredential"/>.
/// </summary>
public class AzureKeyVaultSecretKeyProvider : CachingSecretKeyProvider
{
  private readonly SecretClient _client;
  private readonly string _vaultUri;
  private readonly string _secretName;

  public AzureKeyVaultSecretKeyProvider(AzureKeyVaultOptions options)
    : this(options, null)
  {
  }

  /// <param name="options">Vault URI and secret name.</param>
  /// <param name="client">Optional client, used by tests. When null, a client with <see cref="DefaultAzureCredential"/> is created.</param>
  public AzureKeyVaultSecretKeyProvider(AzureKeyVaultOptions options, SecretClient? client)
  {
    ArgumentNullException.ThrowIfNull(options);
    if (string.IsNullOrWhiteSpace(options.VaultUri))
    {
      throw new SecretProviderException("Azure Key Vault option 'VaultUri' is missing, empty, or whitespace.");
    }

    if (string.IsNullOrWhiteSpace(options.SecretName))
    {
      throw new SecretProviderException("Azure Key Vault option 'SecretName' is missing, empty, or whitespace.");
    }

    _vaultUri = options.VaultUri;
    _secretName = options.SecretName;

    if (client is not null)
    {
      _client = client;
      return;
    }

    if (!Uri.TryCreate(_vaultUri, UriKind.Absolute, out var uri))
    {
      throw new SecretProviderException($"Azure Key Vault option 'VaultUri' ('{_vaultUri}') is not a valid absolute URI.");
    }

    try
    {
      _client = new SecretClient(uri, new DefaultAzureCredential());
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      throw new SecretProviderException($"Could not create Azure Key Vault client for vault '{_vaultUri}'.", ex);
    }
  }

  protected override string SourceDescription => $"Azure Key Vault secret '{_secretName}' in vault '{_vaultUri}'";

  protected override async Task<string?> FetchKeyAsync(CancellationToken cancellationToken)
  {
    try
    {
      var response = await _client.GetSecretAsync(_secretName, cancellationToken: cancellationToken).ConfigureAwait(false);
      return response.Value?.Value;
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (RequestFailedException ex)
    {
      throw new SecretProviderException(
        $"Failed to read {SourceDescription} (HTTP status {ex.Status}, error code '{ex.ErrorCode}').", ex);
    }
    catch (Exception ex)
    {
      throw new SecretProviderException(
        $"Failed to read {SourceDescription} ({ex.GetType().Name}).", ex);
    }
  }
}
