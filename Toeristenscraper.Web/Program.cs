using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Toeristenscraper.Analytics.DbServices;
using Toeristenscraper.Analytics.Options;
using Toeristenscraper.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddResponseCompression(); // pagina gecomprimeerd versturen
builder.Services.AddMemoryCache(); // grenzen van de kaart worden één keer opgehaald en in het geheugen bewaard

builder.Services.AddScoped<AvailabilityDbService>();
builder.Services.AddScoped<RegionBoundaryDbService>();

// connection naar Azure Key Vault (voor productie), dezelfde secrets als de scraper
if (builder.Environment.IsProduction())
{
    builder.Configuration.AddAzureKeyVault(
        new Uri(builder.Configuration["KeyVaultUri"]!),
        new DefaultAzureCredential()); // managed identity van de VM
}

// de presentatielaag leest alleen (NFR-08), elke databasesessie is read-only
string? toeristenDb = builder.Configuration.GetConnectionString("ToeristenDb");
if (string.IsNullOrWhiteSpace(toeristenDb))
{
    throw new InvalidOperationException("ConnectionStrings:ToeristenDb ontbreekt (lokaal in user secrets, in productie in Key Vault)");
}

NpgsqlConnectionStringBuilder connectionString = new NpgsqlConnectionStringBuilder(toeristenDb)
{
    Options = "-c default_transaction_read_only=on"
};
builder.Services.AddDbContext<ToeristenscraperDbContext>(o =>
    o.UseNpgsql(connectionString.ConnectionString, x =>
    {
        x.UseNetTopologySuite();
        x.EnableRetryOnFailure(5);
    }));

// observatiemoment per platform uit appsettings, de app start niet zonder deze instellingen
AnalyticsOptions analyticsOptions = builder.Configuration.GetSection("Analytics").Get<AnalyticsOptions>()
    ?? throw new InvalidOperationException("Sectie 'Analytics' ontbreekt in appsettings.json");

if (analyticsOptions.ObservationOffsetDays.Count == 0)
{
    throw new InvalidOperationException("Analytics:ObservationOffsetDays bevat geen platforms");
}

builder.Services.AddSingleton(analyticsOptions);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseResponseCompression();
app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();