using System.Diagnostics.Metrics;
using System.Linq.Expressions;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using NSubstitute;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Monitoring;
using SimplePasswordManagerService.Business.Repositories;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Monitoring;

// The counters are static and process-wide, so every test class that records them
// must share this collection to run serially.
[CollectionDefinition(Name, DisableParallelization = true)]
public class SpmsMetricsCollection
{
  public const string Name = "SpmsMetrics";
}

[Collection(SpmsMetricsCollection.Name)]
public class BusinessCountersPropertyTests
{
  private const string UserId = "user-1";
  private const string OtherUserId = "user-2";

  public enum Op { Create, ReadAll, ReadExisting, ReadMissing, DeleteExisting, DeleteMissing, DeleteOtherUser }

  /// <summary>Records measurements of the SPMS meter, summed per instrument name.</summary>
  private sealed class CounterListener : IDisposable
  {
    private readonly MeterListener _listener = new();
    private readonly Dictionary<string, long> _totals = new();
    private readonly object _lock = new();

    public CounterListener()
    {
      _listener.InstrumentPublished = (instrument, l) =>
      {
        if (instrument.Meter.Name == SpmsMetrics.MeterName)
        {
          l.EnableMeasurementEvents(instrument);
        }
      };
      _listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
      {
        lock (_lock)
        {
          _totals[instrument.Name] = _totals.GetValueOrDefault(instrument.Name) + value;
        }
      });
      _listener.Start();
    }

    public long Get(string name)
    {
      lock (_lock)
      {
        return _totals.GetValueOrDefault(name);
      }
    }

    public void Dispose() => _listener.Dispose();
  }

  /// <summary>
  /// A CredentialRepo over an in-memory fake collection. No MongoDB is needed.
  /// Filters are expression based, so they are compiled and applied to the in-memory store.
  /// </summary>
  private static (CredentialRepo Repo, List<Credentials> Store) CreateRepo()
  {
    var store = new List<Credentials>();
    var collection = Substitute.For<IMongoCollection<Credentials>>();

    static Func<Credentials, bool> Compile(FilterDefinition<Credentials> filter) =>
      ((Expression<Func<Credentials, bool>>)((ExpressionFilterDefinition<Credentials>)filter).Expression).Compile();

    collection
      .When(c => c.InsertOne(Arg.Any<Credentials>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>()))
      .Do(ci => store.Add(ci.Arg<Credentials>()));

    collection
      .FindSync(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<FindOptions<Credentials, Credentials>>(), Arg.Any<CancellationToken>())
      .Returns(ci =>
      {
        var predicate = Compile(ci.Arg<FilterDefinition<Credentials>>());
        var cursor = Substitute.For<IAsyncCursor<Credentials>>();
        var moved = false;
        cursor.MoveNext(Arg.Any<CancellationToken>()).Returns(_ =>
        {
          var first = !moved;
          moved = true;
          return first;
        });
        cursor.Current.Returns(_ => store.Where(predicate).ToList());
        return cursor;
      });

    DeleteResult Delete(NSubstitute.Core.CallInfo ci)
    {
      var predicate = Compile(ci.Arg<FilterDefinition<Credentials>>());
      var match = store.FirstOrDefault(predicate);
      if (match != null)
      {
        store.Remove(match);
      }
      return new DeleteResult.Acknowledged(match == null ? 0 : 1);
    }

    // The expression extension method may bind to either interface overload.
    collection
      .DeleteOne(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<CancellationToken>())
      .Returns(Delete);
    collection
      .DeleteOne(Arg.Any<FilterDefinition<Credentials>>(), Arg.Any<DeleteOptions>(), Arg.Any<CancellationToken>())
      .Returns(Delete);

    var database = Substitute.For<IMongoDatabase>();
    database.GetCollection<Credentials>(Arg.Any<string>(), Arg.Any<MongoCollectionSettings>()).Returns(collection);
    var client = Substitute.For<IMongoClient>();
    client.GetDatabase(Arg.Any<string>(), Arg.Any<MongoDatabaseSettings>()).Returns(database);

    var keyProvider = Substitute.For<ISecretKeyProvider>();
    keyProvider.GetKeyAsync(Arg.Any<CancellationToken>()).Returns("property-test-key");

    return (new CredentialRepo(client, NullLogger<CredentialRepo>.Instance, keyProvider), store);
  }

  // Feature: monitoring-docs-integrations, Property 8: Business counters equal the number of operations
  // Validates: Requirements 9.2, 9.3, 9.4
  [Property(MaxTest = 100)]
  public Property CountersEqualNumberOfSuccessfulOperations()
  {
    var sequences = Gen.ListOf(Gen.Elements(Enum.GetValues<Op>())).ToArbitrary();

    return Prop.ForAll(sequences, ops =>
    {
      var (repo, store) = CreateRepo();
      using var listener = new CounterListener();
      long expectedCreated = 0, expectedRead = 0, expectedDeleted = 0;

      foreach (var op in ops)
      {
        switch (op)
        {
          case Op.Create:
            repo.CreateCredentials(
              new CredentialsRequest { Email = "a@b.c", Password = "pw", SiteUrl = "https://x", Description = "d" },
              UserId);
            expectedCreated++;
            break;
          case Op.ReadAll:
            repo.GetCredentials(UserId);
            expectedRead++;
            break;
          case Op.ReadExisting:
            if (store.Count > 0)
            {
              var found = repo.GetCredentialsById(store[0].Id, UserId);
              if (found != null) expectedRead++;
            }
            break;
          case Op.ReadMissing:
            if (repo.GetCredentialsById(Guid.NewGuid(), UserId) != null) expectedRead++;
            break;
          case Op.DeleteExisting:
            if (store.Count > 0)
            {
              repo.DeleteCredentials(UserId, store[0].Id);
              expectedDeleted++;
            }
            break;
          case Op.DeleteMissing:
            repo.DeleteCredentials(UserId, Guid.NewGuid());
            break;
          case Op.DeleteOtherUser:
            if (store.Count > 0)
            {
              repo.DeleteCredentials(OtherUserId, store[0].Id);
            }
            break;
        }
      }

      var created = listener.Get("credentials_created");
      var read = listener.Get("credentials_read");
      var deleted = listener.Get("credentials_deleted");

      return (created == expectedCreated && read == expectedRead && deleted == expectedDeleted)
        .Label($"ops=[{string.Join(",", ops)}] created={created}/{expectedCreated} read={read}/{expectedRead} deleted={deleted}/{expectedDeleted}");
    });
  }
}
