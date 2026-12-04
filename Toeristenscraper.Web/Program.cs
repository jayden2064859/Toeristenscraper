using Microsoft.EntityFrameworkCore;
using Toeristenscraper.Analytics.DbServices;
using Toeristenscraper.Analytics.Options;
using Toeristenscraper.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();

builder.Services.AddScoped<AvailabilityDbService>();

// DbContext registreren als service en connecten met de database
builder.Services.AddDbContext<ToeristenscraperDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("ToeristenDb"), x =>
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

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
