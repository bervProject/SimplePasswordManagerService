using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Monitoring;
using SimplePasswordManagerService.Business.Utils;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Repositories;

public class CredentialRepo : ICredentialRepo
{
  private readonly IMongoCollection<Credentials> _collection;
  private readonly IMongoDatabase _database;
  private readonly ILogger<CredentialRepo> _logger;
  private readonly Lazy<string> _secretKey;
  public CredentialRepo(IMongoClient client, ILogger<CredentialRepo> logger, ISecretKeyProvider keyProvider)
  {
    _logger = logger;
    _database = client.GetDatabase("spms");
    _collection = _database.GetCollection<Credentials>("credentials");
    // The provider caches the key, so the blocking wait happens at most once (normally at startup).
    _secretKey = new Lazy<string>(
      () => keyProvider.GetKeyAsync().GetAwaiter().GetResult(),
      LazyThreadSafetyMode.PublicationOnly);
  }

  /// <inheritdoc />
  public async Task<bool> IsHealthy()
  {
    try {
      await _database.RunCommandAsync<BsonDocument>(new BsonDocument { { "ping", 1 } });
      return true;
    } catch (Exception ex) {
      _logger.LogError(ex, "Error when checking healthy");
      return false;
    }
  }

  /// <inheritdoc />
  public Credentials CreateCredentials(CredentialsRequest request, string userId)
  {
    // TODO: using secret managers
    var encryptedEmail = CryptoManager.Encrypt(request.Email, _secretKey.Value);
    // TODO: using secret managers
    var encryptedPassword = CryptoManager.Encrypt(request.Password, _secretKey.Value);
    var newCred = new Credentials()
    {
      Id = Guid.NewGuid(),
      Email = encryptedEmail,
      Password = encryptedPassword,
      SiteUrl = request.SiteUrl,
      Description = request.Description,
      CreatedBy = userId,
      UpdatedBy = userId,
      CreateDateTime = DateTime.Now,
      UpdatedDateTime = DateTime.Now,
    };
    _collection.InsertOne(newCred);
    SpmsMetrics.CredentialsCreated.Add(1);
    return newCred;
  }

  /// <inheritdoc />
  public List<Credentials> GetCredentials(string userId)
  {
    var builder = new FilterDefinitionBuilder<Credentials>();
    var filter = builder.Where(x => x.CreatedBy == userId);
    var result = new List<Credentials>();
    var cursor = _collection.FindSync(filter, new FindOptions<Credentials>());
    while (cursor.MoveNext())
    {
      result.AddRange(cursor.Current);
    }
    SpmsMetrics.CredentialsRead.Add(1);
    return result;
  }

  public void DeleteCredentials(string userId, Guid id)
  {
    var deleted = _collection.DeleteOne(x => x.Id == id && x.CreatedBy == userId);
    if (deleted.DeletedCount > 0)
    {
      SpmsMetrics.CredentialsDeleted.Add(1);
    }
  }

  public Credentials? GetCredentialsById(Guid id, string userId, bool decrypt = false)
  {
    var data = new List<Credentials>();
    var result = _collection.FindSync(x => x.Id == id && x.CreatedBy == userId, new FindOptions<Credentials>()
    {
      Limit = 1,
    });
    while (result.MoveNext())
    {
      data.AddRange(result.Current);
    }
    var resultData = data.FirstOrDefault();
    if (resultData != null)
    {
      SpmsMetrics.CredentialsRead.Add(1);
    }
    if (resultData != null && decrypt)
    {
      // TODO: using secret managers
      resultData.Email = CryptoManager.Decrypt(resultData.Email, _secretKey.Value);
      resultData.Password = CryptoManager.Decrypt(resultData.Password, _secretKey.Value);
    }
    return resultData;
  }
}
