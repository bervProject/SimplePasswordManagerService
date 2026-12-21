using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SimplePasswordManagerService.Integration.Tests;

public class FallbackPolicyTests : IClassFixture<WebApplicationFactory<Program>>
{
  private readonly WebApplicationFactory<Program> _factory;

  public FallbackPolicyTests(WebApplicationFactory<Program> factory)
  {
    _factory = factory;
  }

  // Validates: Requirement 3.3
  [Fact]
  public async Task NonHealthRoute_RequiresSignIn()
  {
    var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
      AllowAutoRedirect = false
    });

    var response = await client.GetAsync("/");

    Assert.True(
      response.StatusCode == HttpStatusCode.Unauthorized ||
      response.StatusCode == HttpStatusCode.Redirect ||
      response.StatusCode == HttpStatusCode.Found,
      $"Expected sign-in challenge but got {(int)response.StatusCode}");

    if (response.StatusCode != HttpStatusCode.Unauthorized)
    {
      var location = response.Headers.Location?.ToString() ?? string.Empty;
      Assert.Contains("login.microsoftonline.com", location, StringComparison.OrdinalIgnoreCase);
    }
  }
}
