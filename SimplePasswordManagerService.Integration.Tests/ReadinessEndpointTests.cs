using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;
namespace SimplePasswordManagerService.Integration.Tests;

public class ReadinessEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
  private const string Secret = "secret-connection-failure-details";
  private readonly WebApplicationFactory<Program> _factory;

  public ReadinessEndpointTests(WebApplicationFactory<Program> factory)
  {
    _factory = factory;
  }

  private HttpClient CreateClient(Func<Task<bool>> isHealthy)
  {
    return _factory.WithWebHostBuilder(builder =>
    {
      builder.ConfigureServices(services =>
      {
        services.RemoveAll<ICredentialRepo>();
        services.AddScoped<ICredentialRepo>(_ => new StubRepo(isHealthy));
      });
    }).CreateClient(new WebApplicationFactoryClientOptions
    {
      AllowAutoRedirect = false
    });
  }

  // Validates: Requirements 2.1, 2.3, 3.2, 5.1, 5.2, 7.2
  [Theory]
  [InlineData("/healthz/ready")]
  [InlineData("/healthz")]
  public async Task Returns200_And_Healthy_When_Repo_Is_Healthy(string route)
  {
    var client = CreateClient(() => Task.FromResult(true));

    var response = await client.GetAsync(route);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
    Assert.Equal("Healthy", json.RootElement.GetProperty("results").GetProperty("mongo").GetProperty("status").GetString());
  }

  // Validates: Requirements 2.4, 3.2, 5.1, 5.2, 7.3
  [Theory]
  [InlineData("/healthz/ready")]
  [InlineData("/healthz")]
  public async Task Returns503_And_Unhealthy_When_Repo_Is_Unhealthy(string route)
  {
    var client = CreateClient(() => Task.FromResult(false));

    var response = await client.GetAsync(route);

    Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Assert.Equal("Unhealthy", json.RootElement.GetProperty("status").GetString());
  }

  // Validates: Requirements 2.4, 3.2, 5.2, 7.3
  [Theory]
  [InlineData("/healthz/ready")]
  [InlineData("/healthz")]
  public async Task Returns503_Without_Exception_Details_When_Repo_Throws(string route)
  {
    var client = CreateClient(() => throw new InvalidOperationException(Secret));

    var response = await client.GetAsync(route);
    var body = await response.Content.ReadAsStringAsync();

    Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    Assert.DoesNotContain(Secret, body);
    Assert.DoesNotContain(nameof(InvalidOperationException), body);
    Assert.DoesNotContain("   at ", body);
  }

  private sealed class StubRepo(Func<Task<bool>> isHealthy) : ICredentialRepo
  {
    public Task<bool> IsHealthy() => isHealthy();
    public Credentials CreateCredentials(CredentialsRequest request, string userId) => throw new NotSupportedException();
    public List<Credentials> GetCredentials(string userId) => throw new NotSupportedException();
    public void DeleteCredentials(string userId, Guid id) => throw new NotSupportedException();
    public Credentials? GetCredentialsById(Guid id, string userId, bool decrypt = false) => throw new NotSupportedException();
  }
}
