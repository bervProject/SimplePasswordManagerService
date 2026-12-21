namespace SimplePasswordManagerService.Healths;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using SimplePasswordManagerService.Business.Repositories;

public class MongoHealthCheck : IHealthCheck
{
  private const string UnavailableDescription = "MongoDB is unavailable";
  private const string ReachableDescription = "MongoDB is reachable";

  private readonly IServiceProvider _serviceProvider;
  private readonly ILogger<MongoHealthCheck> _logger;

  public MongoHealthCheck(IServiceProvider serviceProvider, ILogger<MongoHealthCheck> logger)
  {
    _serviceProvider = serviceProvider;
    _logger = logger;
  }

  public async Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context, CancellationToken cancellationToken = default)
  {
    try
    {
      using var scope = _serviceProvider.CreateScope();
      var credRepo = scope.ServiceProvider.GetRequiredService<ICredentialRepo>();
      var healthy = await credRepo.IsHealthy();
      return healthy
        ? HealthCheckResult.Healthy(ReachableDescription)
        : HealthCheckResult.Unhealthy(UnavailableDescription);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "MongoDB health check failed");
      return HealthCheckResult.Unhealthy(UnavailableDescription);
    }
  }
}
