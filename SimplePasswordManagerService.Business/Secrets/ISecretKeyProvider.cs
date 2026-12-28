namespace SimplePasswordManagerService.Business.Secrets;

public interface ISecretKeyProvider
{
  /// <summary>
  /// Returns the encryption key. The value is cached after the first successful call.
  /// </summary>
  /// <exception cref="SecretProviderException">The key cannot be retrieved or is blank.</exception>
  Task<string> GetKeyAsync(CancellationToken cancellationToken = default);
}
