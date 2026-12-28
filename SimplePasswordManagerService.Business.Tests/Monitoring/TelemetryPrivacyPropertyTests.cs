using System.Diagnostics;
using System.Diagnostics.Metrics;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using NSubstitute;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Monitoring;
using SimplePasswordManagerService.Business.Repositories;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Monitoring;

/// <summary>
/// Runs CredentialRepo against a mocked Mongo collection and captures every metric tag, activity
/// (span) attribute and log record produced, then checks none of them contain user data.
/// Does not need MongoDB.
/// </summary>
public class TelemetryPrivacyPropertyTests
{
  private const string EncryptionKey = "unit-test-encryption-key-0123456789";

  private static Gen<string> Token(string prefix) =>
    Gen.Elements([.. "abcdefghijklmnopqrstuvwxyz0123456789"])
      .ListOf(12)
      .Select(chars => prefix + new string([.. chars]));

  private sealed record UserData(string UserId, string Email, string Password, string SiteUrl)
  {
    public IEnumerable<string> Values => [UserId, Email, Password, SiteUrl];
  }

  private static Arbitrary<UserData> UserDataArb() =>
    (from uid in Token("UID~")
     from email in Token("EML~")
     from pwd in Token("PWD~")
     from site in Token("https://site~")
     select new UserData(uid, email + "@example.com", pwd, site + ".example.org/login"))
    .ToArbitrary();

  private sealed class CapturingLogger<T> : ILogger<T>
  {
    public List<string> Records { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
      Records.Add(Flatten(state));
      return null;
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
      Func<TState, Exception?, string> formatter)
    {
      Records.Add(formatter(state, exception));
      Records.Add(Flatten(state));
      if (exception != null) Records.Add(exception.ToString());
    }

    private static string Flatten<TState>(TState state) =>
      state is IEnumerable<KeyValuePair<string, object?>> kvs
        ? string.Join("|", kvs.Select(kv => $"{kv.Key}={kv.Value}"))
        : state?.ToString() ?? "";
  }

  private static (CredentialRepo Repo, CapturingLogger<CredentialRepo> Logger) CreateRepo()
  {
    var stored = new List<Credentials>();
    var collection = Substitute.For<IMongoCollection<Credentials>>();
    collection.When(c => c.InsertOne(Arg.Any<Credentials>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>()))
      .Do(ci => stored.Add(ci.Arg<Credentials>()));
    collection.FindSync(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<FindOptions<Credentials, Credentials>>(),
        Arg.Any<CancellationToken>())
      .Returns(_ =>
      {
        var cursor = Substitute.For<IAsyncCursor<Credentials>>();
        var moved = false;
        cursor.MoveNext(Arg.Any<CancellationToken>()).Returns(_ => !moved && (moved = true) && stored.Count > 0);
        cursor.Current.Returns(_ => stored.Select(Clone).ToList());
        return cursor;
      });
    collection.DeleteOne(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<CancellationToken>())
      .Returns(_ => new DeleteResult.Acknowledged(1));
    collection.DeleteOne(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<DeleteOptions>(), Arg.Any<CancellationToken>())
      .Returns(_ => new DeleteResult.Acknowledged(1));

    var database = Substitute.For<IMongoDatabase>();
    database.GetCollection<Credentials>(Arg.Any<string>(), Arg.Any<MongoCollectionSettings>()).Returns(collection);
    var client = Substitute.For<IMongoClient>();
    client.GetDatabase(Arg.Any<string>(), Arg.Any<MongoDatabaseSettings>()).Returns(database);

    var provider = Substitute.For<ISecretKeyProvider>();
    provider.GetKeyAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(EncryptionKey));

    var logger = new CapturingLogger<CredentialRepo>();
    return (new CredentialRepo(client, logger, provider), logger);
  }

  private static Credentials Clone(Credentials c) => new()
  {
    Id = c.Id, Email = c.Email, Password = c.Password, SiteUrl = c.SiteUrl, Description = c.Description,
    CreatedBy = c.CreatedBy, UpdatedBy = c.UpdatedBy, CreateDateTime = c.CreateDateTime,
    UpdatedDateTime = c.UpdatedDateTime,
  };

  // Feature: monitoring-docs-integrations, Property 9: Telemetry excludes user and credential data
  // Validates: Requirements 9.6, 11.1, 11.2, 11.3
  [Property(MaxTest = 100)]
  public Property TelemetryDoesNotContainUserOrCredentialData()
  {
    return Prop.ForAll(UserDataArb(), data =>
    {
      var captured = new List<string>();
      var gate = new object();

      using var meterListener = new MeterListener();
      meterListener.InstrumentPublished = (instrument, listener) =>
      {
        if (instrument.Meter.Name == SpmsMetrics.MeterName) listener.EnableMeasurementEvents(instrument);
      };
      meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
      {
        lock (gate)
        {
          captured.Add(instrument.Name);
          foreach (var tag in tags) captured.Add($"{tag.Key}={tag.Value}");
        }
      });
      meterListener.Start();

      using var activityListener = new ActivityListener
      {
        ShouldListenTo = _ => true,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        ActivityStopped = activity =>
        {
          lock (gate)
          {
            captured.Add(activity.DisplayName);
            foreach (var tag in activity.TagObjects) captured.Add($"{tag.Key}={tag.Value}");
            foreach (var ev in activity.Events)
            {
              captured.Add(ev.Name);
              foreach (var tag in ev.Tags) captured.Add($"{tag.Key}={tag.Value}");
            }
          }
        },
      };
      ActivitySource.AddActivityListener(activityListener);

      var (repo, logger) = CreateRepo();
      var created = repo.CreateCredentials(new CredentialsRequest
      {
        Email = data.Email, Password = data.Password, SiteUrl = data.SiteUrl, Description = "d",
      }, data.UserId);
      repo.GetCredentials(data.UserId);
      repo.GetCredentialsById(created.Id, data.UserId, decrypt: true);
      repo.DeleteCredentials(data.UserId, created.Id);

      meterListener.RecordObservableInstruments();
      lock (gate) captured.AddRange(logger.Records);

      string[] snapshot;
      lock (gate) snapshot = [.. captured];
      var leaks = data.Values.Where(v => snapshot.Any(s => s.Contains(v, StringComparison.OrdinalIgnoreCase))).ToList();
      return (leaks.Count == 0).Label($"leaked: {string.Join(", ", leaks)}");
    });
  }
}
