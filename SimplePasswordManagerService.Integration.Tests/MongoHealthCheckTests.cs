using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;
using SimplePasswordManagerService.Healths;

namespace SimplePasswordManagerService.Integration.Tests;

public class MongoHealthCheckTests
{
  private const string Secret = "secret-connection-detail";

  [Fact]
  public async Task Returns_Healthy_When_Repo_Is_Healthy()
  {
    var (check, logger) = Create(new StubRepo(() => Task.FromResult(true)));

    var result = await check.CheckHealthAsync(new HealthCheckContext());

    Assert.Equal(HealthStatus.Healthy, result.Status);
    Assert.Empty(logger.Entries);
  }

  [Fact]
  public async Task Returns_Unhealthy_When_Repo_Returns_False()
  {
    var (check, _) = Create(new StubRepo(() => Task.FromResult(false)));

    var result = await check.CheckHealthAsync(new HealthCheckContext());

    Assert.Equal(HealthStatus.Unhealthy, result.Status);
    Assert.Null(result.Exception);
  }

  [Fact]
  public async Task Returns_Unhealthy_And_Logs_When_Repo_Throws()
  {
    var ex = new InvalidOperationException(Secret);
    var (check, logger) = Create(new StubRepo(() => throw ex));

    var result = await check.CheckHealthAsync(new HealthCheckContext());

    Assert.Equal(HealthStatus.Unhealthy, result.Status);
    Assert.Null(result.Exception);
    Assert.DoesNotContain(Secret, result.Description);
    Assert.Empty(result.Data);
    var entry = Assert.Single(logger.Entries);
    Assert.Equal(LogLevel.Error, entry.Level);
    Assert.Same(ex, entry.Exception);
  }

  [Fact]
  public async Task Returns_Unhealthy_And_Logs_When_Repo_Cannot_Be_Resolved()
  {
    var logger = new ListLogger<MongoHealthCheck>();
    var provider = new ServiceCollection().BuildServiceProvider();
    var check = new MongoHealthCheck(provider, logger);

    var result = await check.CheckHealthAsync(new HealthCheckContext());

    Assert.Equal(HealthStatus.Unhealthy, result.Status);
    Assert.Null(result.Exception);
    var entry = Assert.Single(logger.Entries);
    Assert.Equal(LogLevel.Error, entry.Level);
    Assert.NotNull(entry.Exception);
  }

  private static (MongoHealthCheck, ListLogger<MongoHealthCheck>) Create(ICredentialRepo repo)
  {
    var services = new ServiceCollection();
    services.AddScoped(_ => repo);
    var logger = new ListLogger<MongoHealthCheck>();
    return (new MongoHealthCheck(services.BuildServiceProvider(), logger), logger);
  }

  private sealed class StubRepo(Func<Task<bool>> isHealthy) : ICredentialRepo
  {
    public Task<bool> IsHealthy() => isHealthy();
    public Credentials CreateCredentials(CredentialsRequest request, string userId) => throw new NotSupportedException();
    public List<Credentials> GetCredentials(string userId) => throw new NotSupportedException();
    public void DeleteCredentials(string userId, Guid id) => throw new NotSupportedException();
    public Credentials? GetCredentialsById(Guid id, string userId, bool decrypt = false) => throw new NotSupportedException();
  }

  private sealed class ListLogger<T> : ILogger<T>
  {
    public List<(LogLevel Level, Exception? Exception)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
      Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, exception));
  }
}
