using Microsoft.EntityFrameworkCore;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Analytics.Options;
using Toeristenscraper.Data;
using Toeristenscraper.Data.Entities;

namespace Toeristenscraper.Analytics.DbServices
{
    public class AvailabilityDbService
    {
        private readonly ToeristenscraperDbContext _context; // private readonly field voor de DbContext zodat het alleen binnen de class gebruikt kan worden 
        private readonly AnalyticsOptions _analyticsOptions;
        public AvailabilityDbService(ToeristenscraperDbContext context, AnalyticsOptions analyticsOptions) // Dbcontext uit het Data project wordt gebruikt 
        {
            _context = context;
            _analyticsOptions = analyticsOptions;
        }

        // laatste dag waarop gescraped is (null als er nog geen data is), gebruikt voor de standaardperiode van de presentatielaag
        public async Task<DateOnly?> GetLatestScrapingDateAsync()
        {
            // eerst controleren of er data aanwezig is
            bool hasData = await _context.AccommodationAvailability.AnyAsync();

            if (!hasData)
            {
                return null;
            }

            DateOnly latestScrapingDate = await _context.AccommodationAvailability.MaxAsync(a => a.ScrapingDate); // hoogste ScrapingDate in de hele tabel = de dag van de laatste run
            return latestScrapingDate;
        }
        
        // telt per accommodatie per maand het aantal dagen en het aantal bezette dagen, het percentage berekent OccupancyCalculator
        public async Task<List<AccommodationDayCountDTO>> GetDayCountsAsync(InsightFilter filter)
        {
            if (filter.PlatformId == null)
            {
                throw new ArgumentException("Een platform is verplicht, het observatiemoment verschilt per platform");
            }

            // naam van het platform ophalen, het observatiemoment staat per platformnaam in appsettings.json
            int offsetDays = await GetObservationOffsetDaysAsync(filter.PlatformId.Value);

            // de scrapes van het observatiemoment liggen offsetDays vóór de nachten van de periode
            DateOnly fromScrapingDate = filter.FromDate.AddDays(-offsetDays);
            DateOnly toScrapingDate = filter.ToDate.AddDays(-offsetDays);

            // per accommodatie telt elke nacht zoals die offsetDays dagen vóór die nacht is gescraped (het observatiemoment, BR-19)
            // nachten zonder scrape op dat moment vallen hierdoor vanzelf weg
            // de grenzen op ScrapingDate zorgen dat de database alleen de scrapedagen van het observatiemoment doorzoekt
            IQueryable<AccommodationAvailability> query = _context.AccommodationAvailability
                .Where(a => a.AvailabilityDate >= filter.FromDate && a.AvailabilityDate <= filter.ToDate)
                .Where(a => a.ScrapingDate >= fromScrapingDate && a.ScrapingDate <= toScrapingDate)
                .Where(a => a.ScrapingDate == a.AvailabilityDate.AddDays(-offsetDays));

            // 3. welk platform 
            query = query.Where(a => a.AccommodationListing.PlatformId == filter.PlatformId);
           
            // 4. welk gebied 
            if (filter.RegionName != null) // alleen accommodaties ophalen uit de specifiek meegegeven gebiedsnaam (bijv 'Heerlen', of 'Limburg") 
            {
                if (filter.RegionLevel == RegionLevel.City)
                {
                    query = query.Where(a => a.AccommodationListing.City == filter.RegionName);
                }

                else if (filter.RegionLevel == RegionLevel.Municipality)
                {
                    query = query.Where(a => a.AccommodationListing.Municipality == filter.RegionName);
                }

                else // laatst mogelijke optie is Province
                {
                    query = query.Where(a => a.AccommodationListing.Province == filter.RegionName);
                }
            }
            // 5. per accommodatie per maand de dagen tellen
            List<AccommodationDayCountDTO> dayCounts = await query
                .GroupBy(a => new
                {
                    a.AccommodationListing.PlatformId,
                    a.AccommodationListing.SourceId,
                    a.AccommodationListing.City,
                    a.AccommodationListing.Municipality,
                    a.AccommodationListing.Province,
                    a.AvailabilityDate.Year,
                    a.AvailabilityDate.Month
                })
                .Select(g => new AccommodationDayCountDTO
                {
                    PlatformId = g.Key.PlatformId,
                    SourceId = g.Key.SourceId,
                    City = g.Key.City,
                    Municipality = g.Key.Municipality,
                    Province = g.Key.Province,
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    ObservedDays = g.Count(), // geobserveerde dagen van deze accommodatie in deze maand
                    OccupiedDays = g.Count(a => a.IsAvailable == false), // alleen de niet beschikbare dagen
                    FirstScrapingDate = g.Min(a => a.ScrapingDate),
                    LastScrapingDate = g.Max(a => a.ScrapingDate)
                })
                .ToListAsync();

            return dayCounts;        
        }

        // observatiemoment van een platform: hoeveel dagen vóór de nacht de beschikbaarheid wordt gebruikt (ingesteld per platformnaam in appsettings.json)
        public async Task<int> GetObservationOffsetDaysAsync(int platformId)
        {
            string platformName = await _context.Platform
                .Where(p => p.PlatformId == platformId)
                .Select(p => p.PlatformName)
                .SingleAsync();

            int offsetDays = _analyticsOptions.GetObservationOffsetDays(platformName);
            return offsetDays;
        }

        public async Task<List<Platform>> GetPlatformsAsync()
        {
            List<Platform> platforms = await _context.Platform.OrderBy(p => p.PlatformName).ToListAsync();
            return platforms;
        }


        // alle bestaande gebiedsnamen op het gekozen niveau, voor de keuzelijst in de presentatielaag
        public async Task<List<string>> GetRegionNamesAsync(RegionLevel regionLevel)
        {
            IQueryable<string?> names;
            if (regionLevel == RegionLevel.City)
            {
                names = _context.AccommodationListing.Select(l => l.City);
            }
            else if (regionLevel == RegionLevel.Municipality)
            {
                names = _context.AccommodationListing.Select(l => l.Municipality);
            }
            else
            {
                names = _context.AccommodationListing.Select(l => l.Province);
            }

            List<string> regionNames = await names
                .Where(n => n != null)
                .Distinct()
                .OrderBy(n => n)
                .Select(n => n!) // na de null-check is elke naam gevuld
                .ToListAsync();

            return regionNames;
        }

        // eerste dag waarop gescraped is (null als er nog geen data is), ondergrens voor de datumkeuze
        public async Task<DateOnly?> GetFirstScrapingDateAsync()
        {
            bool hasData = await _context.AccommodationAvailability.AnyAsync();
            if (!hasData)
            {
                return null;
            }

            DateOnly firstScrapingDate = await _context.AccommodationAvailability.MinAsync(a => a.ScrapingDate);
            return firstScrapingDate;
        }
    }
}


    

