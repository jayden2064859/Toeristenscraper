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

            // welke observaties tellen: per nacht één, afhankelijk van het soort inzicht (BR-19)
            IQueryable<AccommodationAvailability> query;
            if (filter.InsightType == InsightType.ForwardBookings)
            {
                if (filter.ReferenceDate == null)
                {
                    throw new ArgumentException("Bij vooruitboekingen is een peildatum verplicht");
                }
                query = GetForwardBookingObservations(filter, filter.ReferenceDate.Value, offsetDays);
            }
            else
            {
                query = GetRealisedObservations(filter, offsetDays);
            }

            // 3. welk platform 
            query = query.Where(a => a.AccommodationListing.PlatformId == filter.PlatformId);
           
            // 4. welk gebied 
            if (filter.RegionName != null) // alleen accommodaties uit het gekozen gebied ophalen (bijv 'Heerlen', 'Limburg' of bij woonplaatsen 'Oosterend|Texel')
            {
                // woonplaatsen komen binnen als 'woonplaats|gemeente', dus bij woonplaatsniveau moet de naam gesplitst worden om de query te kunnen uitvoeren
                if (filter.RegionLevel == RegionLevel.City)
                {
                    string[] regionParts = RegionKey.SplitRegionKey(filter.RegionName);
                    string cityName = regionParts[0];
                    string municipalityName = regionParts[1];

                    query = query.Where(a => a.AccommodationListing.City == cityName && a.AccommodationListing.Municipality == municipalityName);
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

        // gerealiseerde bezetting: elke nacht zoals die offsetDays dagen vóór de nacht is gescraped
        private IQueryable<AccommodationAvailability> GetRealisedObservations(InsightFilter filter, int offsetDays)
        {
            // de scrapes van het observatiemoment liggen offsetDays vóór de nachten van de periode
            DateOnly fromScrapingDate = filter.FromDate.AddDays(-offsetDays);
            DateOnly toScrapingDate = filter.ToDate.AddDays(-offsetDays);

            IQueryable<AccommodationAvailability> query = _context.AccommodationAvailability
                .Where(a => a.AvailabilityDate >= filter.FromDate && a.AvailabilityDate <= filter.ToDate)
                .Where(a => a.ScrapingDate >= fromScrapingDate && a.ScrapingDate <= toScrapingDate)
                .Where(a => a.ScrapingDate == a.AvailabilityDate.AddDays(-offsetDays));
            return query;
        }

        // vooruitboekingen: elke nacht vanaf de peildatum op zijn observatiemoment, maar nooit later dan de peildatum
        private IQueryable<AccommodationAvailability> GetForwardBookingObservations(InsightFilter filter, DateOnly referenceDate, int offsetDays)
        {
            // vanaf deze nacht ligt het observatiemoment na de peildatum, dus telt de scrape van de peildatum zelf
            DateOnly firstNightAfterObservationMoment = referenceDate.AddDays(offsetDays);
            DateOnly fromScrapingDate = filter.FromDate.AddDays(-offsetDays);

            // nachten verder in de toekomst: alleen de scrape van de peildatum
            IQueryable<AccommodationAvailability> fromReferenceDate = _context.AccommodationAvailability
                .Where(a => a.ScrapingDate == referenceDate)
                .Where(a => a.AvailabilityDate >= filter.FromDate && a.AvailabilityDate <= filter.ToDate)
                .Where(a => a.AvailabilityDate >= firstNightAfterObservationMoment);

            // nachten vlak na de peildatum: hun observatiemoment lag al vóór de peildatum, net als bij de gerealiseerde bezetting
            IQueryable<AccommodationAvailability> fromObservationMoment = _context.AccommodationAvailability
                .Where(a => a.AvailabilityDate >= filter.FromDate && a.AvailabilityDate <= filter.ToDate)
                .Where(a => a.AvailabilityDate < firstNightAfterObservationMoment)
                .Where(a => a.ScrapingDate >= fromScrapingDate && a.ScrapingDate < referenceDate)
                .Where(a => a.ScrapingDate == a.AvailabilityDate.AddDays(-offsetDays));

            // samen precies één observatie per nacht
            IQueryable<AccommodationAvailability> query = fromReferenceDate.Concat(fromObservationMoment);
            return query;
        }

        // meest recente scrapedag op of vóór een datum (null als die er niet is), zodat de peildatum altijd een scrapedag is
        public async Task<DateOnly?> GetLatestScrapingDateOnOrBeforeAsync(DateOnly date)
        {
            bool hasData = await _context.AccommodationAvailability.AnyAsync(a => a.ScrapingDate <= date);
            if (!hasData)
            {
                return null;
            }

            DateOnly latestScrapingDate = await _context.AccommodationAvailability
                .Where(a => a.ScrapingDate <= date)
                .MaxAsync(a => a.ScrapingDate);
            return latestScrapingDate;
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
            // wanneer woonplaatsniveau gekozen wordt, worden alle unieke woonplaats/gemeente combinaties opgehaald
            if (regionLevel == RegionLevel.City)
            {
                var uniqueCityMunicipalityPairs = await _context.AccommodationListing
                    .Select(l => new { l.City, l.Municipality })
                    .Where(p => p.City != null && p.Municipality != null)
                    .Distinct()
                    .ToListAsync();

                List<string> regionKeys = new List<string>();
                foreach (var pair in uniqueCityMunicipalityPairs)
                {
                    regionKeys.Add(RegionKey.CreateRegionKey(pair.City!, pair.Municipality!));
                }
                regionKeys.Sort();
                return regionKeys;
            }

            IQueryable<string?> names;
            if (regionLevel == RegionLevel.Municipality)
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

        // locaties van de accommodaties in het gekozen platform en gebied, per listing de laatst gescrapete versie
        public async Task<List<AccommodationPointDTO>> GetPointsAsync(InsightFilter filter)
        {
            // alle listings ophalen die een locatie hebben 
            IQueryable<AccommodationListing> query = _context.AccommodationListing
                .AsNoTracking()
                .Where(l => l.Coordinates != null);

            // zonder platform komen beide platforms mee
            if (filter.PlatformId != null)
            {
                query = query.Where(l => l.PlatformId == filter.PlatformId);
            }

            // alle listings ophalen die in het gekozen gebied liggen, afhankelijk van het gekozen niveau (woonplaats/gemeente/provincie)
            if (filter.RegionName != null)
            {
                if (filter.RegionLevel == RegionLevel.City)
                {
                    string[] regionParts = RegionKey.SplitRegionKey(filter.RegionName);
                    string cityName = regionParts[0];
                    string municipalityName = regionParts[1];
                    query = query.Where(l => l.City == cityName && l.Municipality == municipalityName);
                }
                else if (filter.RegionLevel == RegionLevel.Municipality)
                {
                    query = query.Where(l => l.Municipality == filter.RegionName);
                }
                else
                {
                    query = query.Where(l => l.Province == filter.RegionName);
                }

            }

            // elke listing die aan bovenstaande criteria voldoet mappen naar een DTO, die de web app gebruikt om de locaties op de kaart te zetten
            // deze query haalt alle versies van de listings op, en worden hierna gefiltered op de meest recente scrapeversie van elke listing
            List<AccommodationPointDTO> versions = await query
                .Select(l => new AccommodationPointDTO
                {
                    PlatformId = l.PlatformId,
                    SourceId = l.SourceId,
                    URL = l.URL,
                    Title = l.Title,
                    ScrapingDate = l.ScrapingDate,
                    Coordinates = l.Coordinates!,
                    IsExactLocation = l.IsExactLocation == true
                })
                .ToListAsync();

            // een listing kan meerdere versies hebben, de laatste versie geeft de meest actuele locatie
            List<AccommodationPointDTO> mapPoints = versions
                .GroupBy(v => new { v.PlatformId, v.SourceId }) // anoniem object met de unieke combinatie van PlatformId en SourceId
                .Select(g => g.OrderByDescending(v => v.ScrapingDate).First()) // de meest recente versie van elke listing
                .ToList();

            return mapPoints;

        }
    }
}


    

