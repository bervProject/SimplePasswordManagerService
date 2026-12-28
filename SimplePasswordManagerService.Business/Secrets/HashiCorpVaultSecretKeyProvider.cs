using VaultSharp;
using VaultSharp.Core;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;
using VaultSharp.V1.AuthMethods.Token;

namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Reads the encryption key from a HashiCorp Vault KV v2 secret.
/// Error messages name the address, mount point, path, and field, never tokens, secret IDs, or values.
/// </summary>
public class HashiCorpVaultSecretKeyProvider : CachingSecretKeyProvider
{
  private readonly HashiCorpVaultOptions _options;
  private readonly IVaultClient? _injectedClient;

  public HashiCorpVaultSecretKeyProvider(HashiCorpVaultOptions options, IVaultClient? vaultClient = null)
  {
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _injectedClient = vaultClient;
  }

  private string MountPoint => string.IsNullOrWhiteSpace(_options.MountPoint) ? "secret" : _options.MountPoint;

  private string Field => string.IsNullOrWhiteSpace(_options.Field) ? "key" : _options.Field;

  protected override string SourceDescription =>
    $"HashiCorp Vault secret (address '{_options.Address}', mount point '{MountPoint}', path '{_options.Path}')";

  protected override async Task<string?> FetchKeyAsync(CancellationToken cancellationToken)
  {
    IDictionary<string, object>? data;
    try
    {
      var client = _injectedClient ?? CreateClient();
      var secret = await client.V1.Secrets.KeyValue.V2
        .ReadSecretAsync(_options.Path, null, MountPoint)
        .WaitAsync(cancellationToken)
        .ConfigureAwait(false);
      data = secret?.Data?.Data;
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (SecretProviderException)
    {
      throw;
    }
    catch (VaultApiException ex)
    {
      throw new SecretProviderException(
        $"Failed to read {SourceDescription}: Vault returned HTTP {(int)ex.StatusCode}.", ex);
    }
    catch (Exception ex)
    {
      throw new SecretProviderException(
        $"Failed to read {SourceDescription}: {ex.GetType().Name}.", ex);
    }

    if (data is null || !data.TryGetValue(Field, out var value) || value is null)
    {
      throw new SecretProviderException($"{SourceDescription} has no field '{Field}'.");
    }

    return value.ToString();
  }

  private IVaultClient CreateClient()
  {
    if (string.IsNullOrWhiteSpace(_options.Address))
    {
      throw new SecretProviderException("HashiCorp Vault address is not configured.");
    }

    if (string.IsNullOrWhiteSpace(_options.Path))
    {
      throw new SecretProviderException(
        $"HashiCorp Vault path is not configured (address '{_options.Address}', mount point '{MountPoint}').");
    }

    IAuthMethodInfo auth;
    if (string.Equals(_options.AuthMethod, HashiCorpVaultOptions.TokenAuthMethod, StringComparison.OrdinalIgnoreCase))
    {
      if (string.IsNullOrWhiteSpace(_options.Token))
      {
        throw new SecretProviderException($"HashiCorp Vault Token auth is selected but no token is configured for {SourceDescription}.");
      }

      auth = new TokenAuthMethodInfo(_options.Token);
    }
    else if (string.Equals(_options.AuthMethod, HashiCorpVaultOptions.AppRoleAuthMethod, StringComparison.OrdinalIgnoreCase))
    {
      if (string.IsNullOrWhiteSpace(_options.RoleId) || string.IsNullOrWhiteSpace(_options.SecretId))
      {
        throw new SecretProviderException($"HashiCorp Vault AppRole auth is selected but RoleId or SecretId is not configured for {SourceDescription}.");
      }

      auth = new AppRoleAuthMethodInfo(_options.RoleId, _options.SecretId);
    }
    else
    {
      throw new SecretProviderException(
        $"HashiCorp Vault auth method '{_options.AuthMethod}' is not supported. Use '{HashiCorpVaultOptions.TokenAuthMethod}' or '{HashiCorpVaultOptions.AppRoleAuthMethod}'.");
    }

    return new VaultClient(new VaultClientSettings(_options.Address, auth));
  }
}
