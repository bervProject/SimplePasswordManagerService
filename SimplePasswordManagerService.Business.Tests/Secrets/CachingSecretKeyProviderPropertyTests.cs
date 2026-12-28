using FsCheck;
using FsCheck.Xunit;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Secrets;

public class CachingSecretKeyProviderPropertyTests
{
  private sealed class CountingProvider(string key) : CachingSecretKeyProvider
  {
    private int _fetchCount;

    public int FetchCount => Volatile.Read(ref _fetchCount);

    protected override string SourceDescription => "Counting test provider";

    protected override async Task<string?> FetchKeyAsync(CancellationToken cancellationToken)
    {
      Interlocked.Increment(ref _fetchCount);
      await Task.Yield();
      return key;
    }
  }

  // Feature: monitoring-docs-integrations, Property 5: The external source is called at most once
  // Validates: Requirements 6.2
  [Property(MaxTest = 100)]
  public Property ExternalSourceIsCalledAtMostOnce()
  {
    var keys = Arb.Default.NonEmptyString().Filter(s => !string.IsNullOrWhiteSpace(s.Get));
    var counts = Gen.Choose(1, 50).ToArbitrary();

    return Prop.ForAll(keys, counts, Arb.Default.Bool(), (key, n, concurrent) =>
    {
      var provider = new CountingProvider(key.Get);

      string[] results;
      if (concurrent)
      {
        results = Task.WhenAll(Enumerable.Range(0, n).Select(_ => Task.Run(() => provider.GetKeyAsync())))
          .GetAwaiter().GetResult();
      }
      else
      {
        results = new string[n];
        for (var i = 0; i < n; i++)
        {
          results[i] = provider.GetKeyAsync().GetAwaiter().GetResult();
        }
      }

      return (provider.FetchCount <= 1 && results.All(r => r == key.Get))
        .Label($"N={n}, Concurrent={concurrent}, FetchCount={provider.FetchCount}");
    });
  }
}
