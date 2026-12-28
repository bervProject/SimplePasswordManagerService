using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Secrets;

namespace SimplePasswordManagerService.Business.Tests.Docs;

/// <summary>
/// Checks that every configuration key read by the code is listed in docs/configuration.md.
/// </summary>
public class ConfigurationDocsTest
{
  private static string FindRepoRoot()
  {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir.FullName, "SimplePasswordManagerService.sln"))
        || Directory.Exists(Path.Combine(dir.FullName, "docs")) && File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
      {
        return dir.FullName;
      }
      dir = dir.Parent;
    }
    throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
  }

  private static void AddOptionKeys(ISet<string> keys, string prefix, Type type)
  {
    foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
    {
      var key = prefix + ":" + prop.Name;
      var propType = prop.PropertyType;
      if (propType.IsClass && propType != typeof(string))
      {
        AddOptionKeys(keys, key, propType);
      }
      else
      {
        keys.Add(key);
      }
    }
  }

  private static ISet<string> CollectKeys(string root)
  {
    var keys = new SortedSet<string>(StringComparer.Ordinal);

    AddOptionKeys(keys, SecretProviderOptions.SectionName, typeof(SecretProviderOptions));
    AddOptionKeys(keys, "EncryptSettings", typeof(EncryptSettings));

    // Keys read directly in the web project, found by scanning source for literals.
    var webDir = Path.Combine(root, "SimplePasswordManagerService");
    var sources = Directory.EnumerateFiles(webDir, "*.cs", SearchOption.AllDirectories)
      .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));
    foreach (var file in sources)
    {
      var text = File.ReadAllText(file);
      foreach (Match m in Regex.Matches(text, "\"(OTEL_[A-Z0-9_]+)\""))
      {
        keys.Add(m.Groups[1].Value);
      }
      foreach (Match m in Regex.Matches(text, "GetConnectionString\\(\"([^\"]+)\"\\)"))
      {
        keys.Add("ConnectionStrings:" + m.Groups[1].Value);
      }
    }

    // AzureAd keys that the project sets in appsettings.json.
    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(webDir, "appsettings.json")));
    if (json.RootElement.TryGetProperty("AzureAd", out var azureAd))
    {
      foreach (var p in azureAd.EnumerateObject())
      {
        keys.Add("AzureAd:" + p.Name);
      }
    }
    keys.Add("AzureAd:ClientId");
    keys.Add("AzureAd:ClientSecret");
    return keys;
  }

  [Fact]
  public void EveryConfigurationKeyReadInCodeIsDocumented()
  {
    var root = FindRepoRoot();
    var doc = File.ReadAllText(Path.Combine(root, "docs", "configuration.md"));
    var keys = CollectKeys(root);

    Assert.Contains("ConnectionStrings:mongo", keys);
    Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", keys);
    Assert.Contains("SecretProvider:HashiCorpVault:RoleId", keys);

    var missing = keys.Where(k => !doc.Contains("`" + k + "`", StringComparison.Ordinal)).ToList();
    Assert.True(missing.Count == 0, "Keys missing from docs/configuration.md: " + string.Join(", ", missing));
  }
}
