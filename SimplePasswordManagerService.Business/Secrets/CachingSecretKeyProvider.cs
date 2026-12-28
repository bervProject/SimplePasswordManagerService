namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Base class for providers. Calls the external source once, caches the first successful
/// result for the process lifetime, and rejects blank values.
/// A failed call is not cached, so a later call retries the source.
/// </summary>
public abstract class CachingSecretKeyProvider : ISecretKeyProvider
{
  private readonly SemaphoreSlim _gate = new(1, 1);
  private string? _cachedKey;

  /// <summary>
  /// Names the provider and the secret location, for example "Configuration setting 'EncryptSettings:SecretKey'".
  /// Must never contain the secret value, tokens, or other sensitive data.
  /// </summary>
  protected abstract string SourceDescription { get; }

  public async Task<string> GetKeyAsync(CancellationToken cancellationToken = default)
  {
    var cached = Volatile.Read(ref _cachedKey);
    if (cached is not null)
    {
      return cached;
    }

    await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
    try
    {
      if (_cachedKey is not null)
      {
        return _cachedKey;
      }

      var key = await FetchKeyAsync(cancellationToken).ConfigureAwait(false);
      if (string.IsNullOrWhiteSpace(key))
      {
        throw new SecretProviderException($"{SourceDescription} is missing, empty, or whitespace.");
      }

      Volatile.Write(ref _cachedKey, key);
      return key;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>
  /// Reads the key from the external source. Implementations wrap source errors in
  /// <see cref="SecretProviderException"/> using <see cref="SourceDescription"/>, without secret values.
  /// May return null or blank; the base class rejects those.
  /// </summary>
  protected abstract Task<string?> FetchKeyAsync(CancellationToken cancellationToken);
}
