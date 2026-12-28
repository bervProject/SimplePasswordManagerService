using System.Diagnostics.Metrics;

namespace SimplePasswordManagerService.Business.Monitoring;

/// <summary>
/// Business metrics. Tags are limited to low-cardinality operation data.
/// Never tag with user id, email, site URL, or any credential data.
/// </summary>
public static class SpmsMetrics
{
  public const string MeterName = "SimplePasswordManagerService";

  private static readonly Meter Meter = new(MeterName);

  public static readonly Counter<long> CredentialsCreated =
    Meter.CreateCounter<long>("credentials_created", description: "Number of credentials created.");

  public static readonly Counter<long> CredentialsRead =
    Meter.CreateCounter<long>("credentials_read", description: "Number of credential read operations.");

  public static readonly Counter<long> CredentialsDeleted =
    Meter.CreateCounter<long>("credentials_deleted", description: "Number of credentials deleted.");

  public static readonly Counter<long> SecretProviderFailures =
    Meter.CreateCounter<long>("secret_provider_failures", description: "Number of secret provider failures.");

  /// <summary>Records a secret provider failure, tagged by provider name only.</summary>
  public static void RecordSecretProviderFailure(string provider) =>
    SecretProviderFailures.Add(1, new KeyValuePair<string, object?>("provider", provider));
}
