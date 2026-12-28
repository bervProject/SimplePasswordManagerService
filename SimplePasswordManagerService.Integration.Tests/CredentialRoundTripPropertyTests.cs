using FsCheck;
using FsCheck.Xunit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;

namespace SimplePasswordManagerService.Integration.Tests;

public class CredentialRoundTripPropertyTests : IClassFixture<WebApplicationFactory<Program>>
{
  private readonly ICredentialRepo _repo;

  public CredentialRoundTripPropertyTests(WebApplicationFactory<Program> factory)
  {
    using var scope = factory.Services.CreateScope();
    _repo = scope.ServiceProvider.GetRequiredService<ICredentialRepo>();
  }

  // Feature: monitoring-docs-integrations, Property 6: Encrypt and decrypt round trip
  // **Validates: Requirements 6.4**
  [Fact]
  public void CreateThenReadWithDecryption_ReturnsOriginalEmailAndPassword()
  {
    var property = Prop.ForAll(
      Arb.From<NonEmptyString>(),
      Arb.From<NonEmptyString>(),
      (email, password) =>
      {
        var userId = $"pbt-{Guid.NewGuid()}";
        var created = _repo.CreateCredentials(new CredentialsRequest
        {
          Email = email.Get,
          Password = password.Get,
          Description = "pbt",
          SiteUrl = "pbt",
        }, userId);
        try
        {
          var read = _repo.GetCredentialsById(created.Id, userId, decrypt: true);
          return read != null && read.Email == email.Get && read.Password == password.Get;
        }
        finally
        {
          _repo.DeleteCredentials(userId, created.Id);
        }
      });

    // FsCheck's default is 100 iterations.
    Check.One(Config.QuickThrowOnFailure, property);
  }
}
