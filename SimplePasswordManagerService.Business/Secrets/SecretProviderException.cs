namespace SimplePasswordManagerService.Business.Secrets;

/// <summary>
/// Thrown when a secret key provider cannot return a key.
/// Messages must name the provider and secret location, and must never contain secret values.
/// </summary>
public class SecretProviderException : Exception
{
  public SecretProviderException()
  {
  }

  public SecretProviderException(string message) : base(message)
  {
  }

  public SecretProviderException(string message, Exception? innerException) : base(message, innerException)
  {
  }
}
