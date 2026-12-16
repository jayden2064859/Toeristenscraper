using Microsoft.EntityFrameworkCore;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Analytics.Options;
using Toeristenscraper.Data;
using Toeristenscraper.Data.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace Toeristenscraper.Analytics.DbServices
{
    public class AvailabilityDbService
    {
        private readonly ToeristenscraperDbContext _context; // private readonly field voor de DbContext zodat het alleen binnen de class gebruikt kan worden 
        private readonly AnalyticsOptions _analyticsOptions;
        private readonly IMemoryCache _cache;

        public AvailabilityDbService(ToeristenscraperDbContext context, AnalyticsOptions analyticsOptions, IMemoryCache cache)
        {
            _context = context;
            _analyticsOptions = analyticsOptions;
            _cache = cache;
        }

        // laatste dag waarop gescraped is (null als er nog geen data is)
        // de Max over de hele tabel is zwaar en verandert alleen na een run, daarom 10 minuten bewaard
        public async Task<DateOnly?> GetLatestScrapingDateAsync()
        {
            DateOnly? cachedDate;
            if (_cache.TryGetValue("latestScrapingDate", out cachedDate))
            {
                return cachedDate;
            }

            DateOnly? latestScrapingDate = null;
            bool hasData = await _context.AccommodationAvailability.AnyAsync();
            if (hasData)
            {
                latestScrapingDate = await _context.AccommodationAvailability.MaxAsync(a => a.ScrapingDate);
            }

            _cache.Set("latestScrapingDate", latestScrapingDate, TimeSpan.FromMinutes(10));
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

            // welke observaties tellen: per nacht één, afhankelijk van het soort inzicht 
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

            // 3. de listings van het gekozen platform en gebied
            // de beschikbaarheid wordt hierna zonder join geteld, wat sneller is op de gecomprimeerde chunks
            IQueryable<AccommodationListing> listings = _context.AccommodationListing
                .AsNoTracking()
                .Where(l => l.PlatformId == filter.PlatformId);

            if (filter.RegionName != null)
            {
                if (filter.RegionLevel == RegionLevel.City)
                {
                    string[] regionParts = RegionKey.SplitRegionKey(filter.RegionName);
                    string cityName = regionParts[0];
                    string municipalityName = regionParts[1];
                    listings = listings.Where(l => l.City == cityName && l.Municipality == municipalityName);
                }
                else if (filter.RegionLevel == RegionLevel.Municipality)
                {
                    listings = listings.Where(l => l.Municipality == filter.RegionName);
                }
                else
                {
                    listings = listings.Where(l => l.Province == filter.RegionName);
                }
            }

            // per listing-ID alleen de velden die nodig zijn
            var listingsById = await listings
                .Select(l => new { l.AccommodationListingId, l.PlatformId, l.SourceId, l.City, l.Municipality, l.Province })
                .ToDictionaryAsync(l => l.AccommodationListingId);

            // 4. per listing-ID per maand tellen
            var counts = await query
                .GroupBy(a => new { a.AccommodationListingId, a.AvailabilityDate.Year, a.AvailabilityDate.Month })
                .Select(g => new
                {
                    g.Key.AccommodationListingId,
                    g.Key.Year,
                    g.Key.Month,
                    ObservedDays = g.Count(),
                    OccupiedDays = g.Count(a => a.IsAvailable == false),
                    FirstScrapingDate = g.Min(a => a.ScrapingDate),
                    LastScrapingDate = g.Max(a => a.ScrapingDate)
                })
                .ToListAsync();

            // 5. alleen de listings van het gekozen platform en gebied houden
            // een accommodatie kan meerdere listing-versies hebben, die worden samengevoegd per PlatformId en SourceId
            List<AccommodationDayCountDTO> dayCounts = counts
                .Where(c => listingsById.ContainsKey(c.AccommodationListingId))
                .Select(c => new { Count = c, Listing = listingsById[c.AccommodationListingId] })
                .GroupBy(x => new { x.Listing.PlatformId, x.Listing.SourceId, x.Listing.City, x.Listing.Municipality, x.Listing.Province, x.Count.Year, x.Count.Month })
                .Select(g => new AccommodationDayCountDTO
                {
                    PlatformId = g.Key.PlatformId,
                    SourceId = g.Key.SourceId,
                    City = g.Key.City,
                    Municipality = g.Key.Municipality,
                    Province = g.Key.Province,
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    ObservedDays = g.Sum(x => x.Count.ObservedDays),
                    OccupiedDays = g.Sum(x => x.Count.OccupiedDays),
                    FirstScrapingDate = g.Min(x => x.Count.FirstScrapingDate),
                    LastScrapingDate = g.Max(x => x.Count.LastScrapingDate)
                })
                .ToList();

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
            DateOnly? cachedDate;
            if (_cache.TryGetValue("firstScrapingDate", out cachedDate))
            {
                return cachedDate;
            }

            bool hasData = await _context.AccommodationAvailability.AnyAsync();
            if (!hasData)
            {
                return null;
            }
            DateOnly firstScrapingDate = await _context.AccommodationAvailability.MinAsync(a => a.ScrapingDate);

            _cache.Set("firstScrapingDate", firstScrapingDate, TimeSpan.FromDays(1)); // 1 dag bewaren, want er wordt dagelijks 1x gescraped
            return firstScrapingDate;
        }

        // locaties van de accommodaties in het gekozen platform en gebied, per listing de laatst gescrapete versie
        public async Task<List<AccommodationPointDTO>> GetPointsAsync(InsightFilter filter, string? kvkNumber = null)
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

            // zoeken op KvK-nummer (alle listings van die verhuurder ophalen)
            if (kvkNumber != null)
            {
                query = query.Where(l => l.KVKNumber == kvkNumber);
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
                    City = l.City,
                    ScrapingDate = l.ScrapingDate,
                    KVKNumber = l.KVKNumber,
                    RegistrationNumber = l.AccommodationEstablishment != null ? l.AccommodationEstablishment.RegistrationNumber : null,
                    Coordinates = l.Coordinates!,
                    IsExactLocation = l.IsExactLocation == true
                })
                .ToListAsync();

            // een listing kan meerdere versies hebben, de laatste versie geeft de meest actuele locatie
            List<AccommodationPointDTO> mapPoints = versions
                .GroupBy(v => new { v.PlatformId, v.SourceId }) // anoniem object met de unieke combinatie van PlatformId en SourceId
                .Select(g => g.OrderByDescending(v => v.ScrapingDate).First()) // de meest recente versie van elke listing
                .ToList();

            // laatst bekende reviews per accommodatie, over alle listingversies heen
            // een review wordt alleen opgeslagen als aantal of score verandert, en hangt dan aan de versie van dat moment
            var reviewVersions = await _context.AccommodationReview
                .Where(r => query.Any(l => l.AccommodationListingId == r.AccommodationListingId))
                .Select(r => new { r.AccommodationListing.PlatformId, r.AccommodationListing.SourceId, r.ReviewCount, r.AverageReviewScore, r.ScrapingDate, r.AccommodationReviewId })
                .ToListAsync();

            var latestReviews = reviewVersions
                .GroupBy(r => r.PlatformId + "|" + r.SourceId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ScrapingDate).ThenByDescending(r => r.AccommodationReviewId).First());

            foreach (AccommodationPointDTO point in mapPoints)
            {
                // tijdens een testquery op de VM is een nepnummer gevonden dat door meerdere (8) verhuurders wordt gebruikt,
                // en dus ongerelateerde listings aan elkaar koppelt. deze wordt daarom expliciet genegeerd
                if (point.RegistrationNumber == "NLD00000000000000000000")
                {
                    point.RegistrationNumber = null;
                }

                var review = latestReviews.GetValueOrDefault(point.PlatformId + "|" + point.SourceId);
                if (review != null)
                {
                    point.ReviewCount = review.ReviewCount;
                    point.AverageReviewScore = review.AverageReviewScore;
                }
            }

            return mapPoints;

        }

        // aantal accommodaties per KvK-nummer in heel Nederland, voor het aantal achter het nummer in de popup
        // verandert alleen na een run, daarom 6 uur bewaard
        public async Task<Dictionary<string, int>> GetKvkCountsAsync()
        {
            Dictionary<string, int>? cached;
            if (_cache.TryGetValue("kvkCounts", out cached) && cached != null)
            {
                return cached;
            }

            var accommodations = await _context.AccommodationListing
                .Where(l => l.KVKNumber != null)
                .Select(l => new { l.KVKNumber, l.PlatformId, l.SourceId })
                .Distinct()
                .ToListAsync();

            Dictionary<string, int> counts = accommodations
                .GroupBy(a => a.KVKNumber!)
                .ToDictionary(g => g.Key, g => g.Count());

            _cache.Set("kvkCounts", counts, TimeSpan.FromHours(6));
            return counts;
        }
    }
}


    

