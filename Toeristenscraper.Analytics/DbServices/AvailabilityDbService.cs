using Microsoft.EntityFrameworkCore;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Data;
using Toeristenscraper.Data.Entities;

namespace Toeristenscraper.Analytics.DbServices
{
    public class AvailabilityDbService
    {
        private readonly ToeristenscraperDbContext _context; // private readonly field voor de DbContext zodat het alleen binnen de class gebruikt kan worden 
        public AvailabilityDbService(ToeristenscraperDbContext context) // Dbcontext uit het Data project wordt gebruikt 
        {
            _context = context;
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
            // per accommodatie telt elke dag zoals die op die dag zelf is gescraped
            // dagen die nog niet gescraped zijn vallen hierdoor vanzelf weg
            // de grenzen op ScrapingDate zorgen dat de database alleen de scrapedagen van de periode doorzoekt
            IQueryable<AccommodationAvailability> query = _context.AccommodationAvailability
                .Where(a => a.AvailabilityDate >= filter.FromDate && a.AvailabilityDate <= filter.ToDate)
                .Where(a => a.ScrapingDate >= filter.FromDate && a.ScrapingDate <= filter.ToDate)
                .Where(a => a.AvailabilityDate == a.ScrapingDate);

            // 3. welk platform (null = alle platforms)
            if (filter.PlatformId != null)
            {
                query = query.Where(a => a.AccommodationListing.PlatformId == filter.PlatformId);
            }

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


    

