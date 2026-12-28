using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.UI;
using MongoDB.Driver;
using SimplePasswordManagerService.Monitoring;
using SimplePasswordManagerService.Business.Monitoring;
using SimplePasswordManagerService.Business.Models;
using SimplePasswordManagerService.Business.Repositories;
using SimplePasswordManagerService.Business.Secrets;
using Microsoft.Extensions.Options;
using SimplePasswordManagerService.Healths;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Add mongo
builder.Services.AddSpmsTelemetry(builder.Configuration);

var mongoConnectionString = builder.Configuration.GetConnectionString("mongo");

// Add secret settings
builder.Services.Configure<EncryptSettings>(builder.Configuration.GetSection("EncryptSettings"));
builder.Services.AddSecretKeyProvider(builder.Configuration);

if (!string.IsNullOrWhiteSpace(mongoConnectionString))
{
  var mongoClient = new MongoClient(mongoConnectionString);
  builder.Services.AddSingleton<IMongoClient>(mongoClient);
}
builder.Services.AddScoped<ICredentialRepo, CredentialRepo>();

builder.Services.AddHealthChecks()
  .AddCheck("self", () => HealthCheckResult.Healthy(), tags: new[] { "live" })
  .AddCheck<MongoHealthCheck>("mongo", tags: new[] { "ready" });

// Add services to the container.
builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"));
builder.Services.AddControllersWithViews()
    .AddMicrosoftIdentityUI();

builder.Services.AddAuthorization(options =>
{
  // By default, all incoming requests will be authorized according to the default policy
  options.FallbackPolicy = options.DefaultPolicy;
});

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor()
    .AddMicrosoftIdentityConsentHandler();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
  options.ForwardedHeaders =
      ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();

// Resolve the encryption key at startup. A failure stops startup, with no fallback to another provider.
// Only the provider name is recorded. Never log or tag the key or any provider secret.
var secretProviderName = app.Configuration[$"{SecretProviderOptions.SectionName}:Provider"]
  is { Length: > 0 } configuredProvider ? configuredProvider : SecretProviderOptions.ConfigurationProvider;
try
{
  // Reading Value runs options validation, so unknown names and blank options fail here.
  _ = app.Services.GetRequiredService<IOptions<SecretProviderOptions>>().Value;
  await app.Services.GetRequiredService<ISecretKeyProvider>().GetKeyAsync();
}
catch
{
  SpmsMetrics.RecordSecretProviderFailure(secretProviderName);
  throw;
}

app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
  app.UseExceptionHandler("/Error");
  // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
  app.UseHsts();
}
else
{
  app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();

app.UseAuthorization();

var readyOptions = new HealthCheckOptions {
  Predicate = r => r.Tags.Contains("ready"),
  ResponseWriter = HealthResponseWriter.WriteAsync
};
app.MapHealthChecks("/healthz/live", new HealthCheckOptions {
  Predicate = r => r.Tags.Contains("live"),
  ResponseWriter = HealthResponseWriter.WriteAsync
}).AllowAnonymous();
app.MapHealthChecks("/healthz/ready", readyOptions).AllowAnonymous();
app.MapHealthChecks("/healthz", readyOptions).AllowAnonymous();
app.MapControllers();
app.MapBlazorHub();
app.MapFallbackToPage("/_Host");


app.Run();

public partial class Program { }
