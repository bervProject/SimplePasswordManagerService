using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;
namespace SimplePasswordManagerService.Integration.Tests;
public class LivenessEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
  private readonly WebApplicationFactory<Program> _factory;
  public LivenessEndpointTests(WebApplicationFactory<Program> factory)
  {
    _factory = factory;
  }
  private static HttpClient CreateAnonymousClient(WebApplicationFactory<Program> factory)
  {
    return factory.CreateClient(new WebApplicationFactoryClientOptions
    {
      AllowAutoRedirect = false
    });
  }
  // Validates: Requirements 1.1, 1.3, 3.1, 7.1
  [Fact]
  public async Task Live_Anonymous_ReturnsOkAndHealthy()
  {
    var client = CreateAnonymousClient(_factory);
    var response = await client.GetAsync("/healthz/live");
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
  }
  // Validates: Requirement 1.2
  [Fact]
  public async Task Live_ListsOnlySelfCheck()
  {
    var client = CreateAnonymousClient(_factory);
    var response = await client.GetAsync("/healthz/live");
    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var names = doc.RootElement.GetProperty("results").EnumerateObject().Select(p => p.Name).ToList();
    Assert.Equal(new[] { "self" }, names);
  }
  // Validates: Requirement 1.4
  [Fact]
  public async Task Live_WhenRepoUnhealthy_ReturnsOk()
  {
    var factory = _factory.WithWebHostBuilder(builder =>
    {
      builder.ConfigureServices(services =>
      {
        services.RemoveAll<ICredentialRepo>();
        services.AddScoped<ICredentialRepo, UnhealthyRepo>();
      });
    });
    var client = CreateAnonymousClient(factory);
    var response = await client.GetAsync("/healthz/live");
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
  }
  private sealed class UnhealthyRepo : ICredentialRepo
  {
    public Task<bool> IsHealthy() => Task.FromResult(false);
    public Credentials CreateCredentials(CredentialsRequest request, string userId) => throw new NotSupportedException();
    public List<Credentials> GetCredentials(string userId) => throw new NotSupportedException();
    public void DeleteCredentials(string userId, Guid id) => throw new NotSupportedException();
    public Credentials? GetCredentialsById(Guid id, string userId, bool decrypt = false) => throw new NotSupportedException();
  }
}
