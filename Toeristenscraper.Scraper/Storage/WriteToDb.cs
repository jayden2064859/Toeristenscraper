using Microsoft.EntityFrameworkCore;
using Toeristenscraper.Data;
using Toeristenscraper.Data.Entities;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Orchestration;
using Toeristenscraper.Scraper.Reporting;

namespace Toeristenscraper.Scraper.Storage
{
    public class WriteToDb(ToeristenscraperDbContext db, RegionDbService regionDbService, ILogger<WriteToDb> logger)
    {
        public const int BatchSize = 100;

        // zorgt ervoor dat platforms niet tegelijk naar de database schrijven (voorkomt dubbele inserts in de db).
        // static, omdat elk platform een eigen WriteToDb-instantie heeft (eigen scope), maar het slot gedeeld moet worden
        private static readonly SemaphoreSlim dbWriteLock = new SemaphoreSlim(1, 1);

        // slaat een batch op en geeft het aantal mislukte listings terug. bij een onbereikbare database wordt de fout doorgegeven (platform stopt),
        // bij een andere fout wordt alleen deze batch overgeslagen
        public async Task<int> SaveBatchAsync(int platformId, string platformName, DateOnly scrapingDate, List<ScrapedAccommodation> batch, PlatformRunStats stats, CancellationToken ct)
        {
            int failed = 0;
            await dbWriteLock.WaitAsync(ct);
            try
            {
                await WriteBatchAsync(platformId, scrapingDate, batch, stats, ct);
                stats.ProcessedListingsCount += batch.Count;
                if (batch.Count > 0)
                {
                    logger.LogInformation("{Platform}: {ProcessedListingsCount}/{UniqueListingsCount} listings processed.", platformName, stats.ProcessedListingsCount, stats.UniqueListingsCount);
                }
            }
            catch (Exception ex)
            {
                if (ScrapeErrorClassifier.IsDatabaseUnavailable(ex))
                {
                    throw;
                }
                logger.LogError(ex, "Batch of {Count} listings on {Platform} not saved: {Error}", batch.Count, platformName, ex.InnerException?.Message ?? ex.Message);
                failed = batch.Count;
            }
            finally
            {
                dbWriteLock.Release();
            }
            batch.Clear();
            return failed;
        }

        // methode die de gehele logica voor het opslaan van een listing-batch uitvoert 
        private async Task WriteBatchAsync(int platformId, DateOnly scrapingDate, IReadOnlyList<ScrapedAccommodation> batch, PlatformRunStats stats, CancellationToken ct)
        {
            if (batch.Count == 0)
            {
                return;
            }

            // lijst van sourceIds van alle opgehaalde listings maken
            List<string> sourceIds = batch.Select(item => item.Accommodation.SourceId).ToList();

            // listings die vandaag al zijn opgeslagen worden normaal al in de orchestrator overgeslagen, vóór de requests.
            // komt er toch een langs (bijv. twee processen tegelijk), dan worden beschikbaarheid en kamers niet nog een keer opgeslagen.
            // anders faalt de hele batch op de primaire sleutel van de beschikbaarheid en worden kamers dubbel vastgelegd
            List<string> alreadyScrapedToday = await db.AccommodationAvailability
                .Where(a => a.ScrapingDate == scrapingDate && a.AccommodationListing.PlatformId == platformId && sourceIds.Contains(a.AccommodationListing.SourceId))
                .Select(a => a.AccommodationListing.SourceId)
                .Distinct()
                .ToListAsync(ct);

            // meest recent opgeslagen versie van een AccommodationListing-record uit de database ophalen
            Dictionary<string, AccommodationListing> latestListings = await db.AccommodationListing
                .Where(l => l.PlatformId == platformId && sourceIds.Contains(l.SourceId))
                .GroupBy(l => l.SourceId)
                .Select(g => g.OrderByDescending(l => l.ScrapingDate)
                .ThenByDescending(l => l.AccommodationListingId) // deze is alleen nodig als er meerdere versies gescraped worden op één dag.  
                .First())
                .ToDictionaryAsync(l => l.SourceId, ct);

            // alle reviews van de listings in deze groep ophalen (inclusief de listing, voor de SourceId)
            List<AccommodationReview> existingReviews = await db.AccommodationReview
                .Include(r => r.AccommodationListing)
                .Where(r => r.AccommodationListing.PlatformId == platformId && sourceIds.Contains(r.AccommodationListing.SourceId))
                .ToListAsync(ct);

            // per listing de meest recente review bewaren, over alle versies van de listing heen
            Dictionary<string, AccommodationReview> latestReviews = existingReviews
                .GroupBy(r => r.AccommodationListing.SourceId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ScrapingDate)
                    .ThenByDescending(r => r.AccommodationReviewId)
                    .First());

            // bestaande vestigingen met de registratienummers uit deze batch ophalen
            List<string> registrationNumbers = new List<string>();
            foreach (ScrapedAccommodation item in batch)
            {
                if (item.Details.RegistrationNumber != null && !registrationNumbers.Contains(item.Details.RegistrationNumber))
                {
                    registrationNumbers.Add(item.Details.RegistrationNumber);
                }
            }

            // bestaande vestigingen (registratienummers) in een dictionary zetten, zodat er opgezocht kan worden of een registratienummer uit de gescrapete batch al in de database staat
            Dictionary<string, AccommodationEstablishment> establishments = await db.AccommodationEstablishment
                .Where(e => registrationNumbers.Contains(e.RegistrationNumber))
                .ToDictionaryAsync(e => e.RegistrationNumber, ct);

            // meest recente set voorzieningen per listing (over alle versies van de listing heen), om wijzigingen te herkennen
            List<AccommodationAmenity> existingAmenities = await db.AccommodationAmenity
                .Include(a => a.AccommodationListing)
                .Where(a => a.AccommodationListing.PlatformId == platformId && sourceIds.Contains(a.AccommodationListing.SourceId))
                .ToListAsync(ct);

            Dictionary<string, HashSet<string>> latestAmenitySets = new Dictionary<string, HashSet<string>>();
            foreach (IGrouping<string, AccommodationAmenity> group in existingAmenities.GroupBy(a => a.AccommodationListing.SourceId))
            {
                DateOnly latestDate = group.Max(a => a.ScrapingDate);
                latestAmenitySets[group.Key] = group.Where(a => a.ScrapingDate == latestDate).Select(a => a.AmenityValue).ToHashSet(); 
            }

            // alle kamer-rijen (van alle scrapedatums) ophalen en ze in een lijst zetten, zodat voor elk van deze kamers gecontroleerd kan worden of de set van voorzieningen inhoudelijk gewijzigd is. 
            // alleen in dat geval wordt de nieuwe set opgeslagen, anders niet
            var accommodationRooms = await db.AccommodationRoom
                .Where(r => r.AccommodationListing.PlatformId == platformId && sourceIds.Contains(r.AccommodationListing.SourceId)) // alleen kamers met het desbetreffende platformId en die gelinked zijn aan een listing waarvan het source-id in de huidige scrape gevonden is
                .Where(r => r.AccommodationRoomAmenities.Any()) // alleen kamers meenemen die minstens 1 voorziening hebben
                .Select(r => new 
                { 
                    r.AccommodationRoomId, 
                    r.AccommodationListing.SourceId, 
                    r.SourceRoomId, 
                    r.ScrapingDate
                })
                .ToListAsync(ct);

            // de laatste versies van elke kamer-rij bepalen 
            List<int> latestRoomIds = accommodationRooms
                .GroupBy(r => ( r.SourceId, r.SourceRoomId ?? "")) // sommige kamer-rijen hebben geen sourceRoomId, want listings zonder afzonderlijke kamers worden alsnog als een kamerrij opgeslagen met SourceRoomId NULL
                .Select(g => g // voor elke groep de kamers sorteren op scrapingdate en accommodationroomid, om de meest recente versie van een kamer-rij te bepalen
                    .OrderByDescending(r => r.ScrapingDate)
                    .ThenByDescending(r => r.AccommodationRoomId)
                    .First().AccommodationRoomId) // alleen accommodationroomid is nodig als returnwaarde
                .ToList();

            // alleen de voorzieningen van de laatste kamer-rij per kamer ophalen (de huidige set van die kamer)
            var latestAccommodationRoomAmenities = await db.AccommodationRoomAmenity
                .Where(a => latestRoomIds.Contains(a.AccommodationRoomId))
                .Select(a => new 
                { 
                    a.AccommodationRoom.AccommodationListing.SourceId, 
                    a.AccommodationRoom.SourceRoomId, 
                    a.AmenityValue 
                })
                .ToListAsync(ct);

            // huidige set voorzieningen per kamer, met als sleutel (SourceId van de listing, SourceRoomId)
            Dictionary<(string, string), HashSet<string>> latestRoomAmenitySets = latestAccommodationRoomAmenities
                .GroupBy(a => (a.SourceId, a.SourceRoomId ?? ""))
                .ToDictionary(g => g.Key, g => g.Select(a => a.AmenityValue).ToHashSet());

            List<AccommodationAvailability> availabilityRows = new List<AccommodationAvailability>();
            int newListings = 0;
            int newReviews = 0;
            int newAmenitySets = 0;
            int newAmenities = 0;
            int newRoomAmenities = 0;
            int newRoomAmenitySets = 0;
            int newRooms = 0;
            int unchangedListings = 0;
            int skippedAlreadyScraped = 0;
            int listingsWithAvailability = 0;


            // meest recent opgeslagen versie van een listing vergelijken met de huidig gescrapete versie. Als er een waarde gewijzigd is, wordt er een nieuw record gemaakt
            foreach (ScrapedAccommodation item in batch)
            {
                // vestiging opzoeken of aanmaken 
                AccommodationEstablishment? establishment = null;
                string? registrationNumber = item.Details.RegistrationNumber;
                if (registrationNumber != null)
                {
                    // controleren of het registratienummer van de huidig doorlopen listing al in de dictionary van bestaande registratienummers staat
                    establishment = establishments.GetValueOrDefault(registrationNumber);
                    if (establishment == null)
                    {
                        establishment = new AccommodationEstablishment { RegistrationNumber = registrationNumber };
                        db.AccommodationEstablishment.Add(establishment);
                        establishments[registrationNumber] = establishment; // nieuw aangemaakte establishment toevoegen aan de dictionary zodat het niet opnieuw aangemaakt kan worden
                    }
                }
                // woonplaats, gemeente en provincie bepalen met PostGIS (ST_Contains via NetTopologySuite). null wanneer er geen coördinaten zijn of het punt buiten Nederland ligt
                LocalityBoundary? region = await regionDbService.LookupRegionAsync(item.Accommodation.Latitude, item.Accommodation.Longitude, ct);
                AccommodationListing candidate = ListingMapper.MapListing(item, platformId, region, establishment, scrapingDate);
               
                // laatst opgeslagen versie opzoeken, null als de listing nog niet in de database staat
                AccommodationListing? latest = latestListings.GetValueOrDefault(candidate.SourceId);

                AccommodationListing listing;
                if (latest == null || ListingMapper.HasListingChanged(latest, candidate))
                {
                    db.AccommodationListing.Add(candidate);
                    listing = candidate;
                    newListings += 1;
                }
                else
                {
                    listing = latest;
                    unchangedListings += 1;
                    logger.LogDebug("Scraped listing {SourceId} has seen no changes since last saved version, skipped saving to database", candidate.SourceId);
                }

                // review alleen opslaan als het aantal reviews of de gemiddelde score gewijzigd is
                int? reviewCount = item.Details.ReviewCount ?? item.Accommodation.ReviewCount;
                decimal? reviewScore = item.Details.AverageReviewScore ?? item.Accommodation.AverageReviewScore;

                if (reviewCount != null || reviewScore != null)
                {
                    // laatst opgeslagen review opzoeken, null als er nog geen review is
                    AccommodationReview? latestReview = latestReviews.GetValueOrDefault(candidate.SourceId);

                    if (latestReview == null || latestReview.ReviewCount != reviewCount || latestReview.AverageReviewScore != reviewScore)
                    {
                        // nieuwe review toevoegen
                        db.AccommodationReview.Add(new AccommodationReview
                        {
                            AccommodationListing = listing,
                            ReviewCount = reviewCount,
                            AverageReviewScore = reviewScore,
                            ScrapingDate = scrapingDate
                        });
                        newReviews += 1;
                    }
                }

                if (alreadyScrapedToday.Contains(candidate.SourceId))
                {
                    skippedAlreadyScraped += 1;
                    logger.LogDebug("Listing {SourceId} already scraped on {ScrapingDate:yyyy-MM-dd}, availability and rooms skipped", candidate.SourceId, scrapingDate);
                    continue;
                }

                // kamerinfo met prijsobservatie
                AccommodationDetails details = item.Details;
                if (details.CheckInDate != null && details.CheckOutDate != null) 
                {
                    foreach (RoomDetails room in details.Rooms)
                    {
                        AccommodationRoom roomRow = new AccommodationRoom
                        {
                            AccommodationListing = listing,
                            SourceRoomId = room.SourceRoomId,
                            RoomType = room.RoomType,
                            RoomSize = room.RoomSize,
                            MaxCapacity = room.MaxCapacity,
                            BedCount = room.BedCount,
                            BedType = room.BedType,
                            TotalPrice = room.TotalPrice,
                            TaxIncluded = room.TaxIncluded,
                            TaxAmount = room.TaxAmount,
                            CheckInDate = details.CheckInDate.Value,
                            CheckOutDate = details.CheckOutDate.Value,
                            AdultCount = details.AdultCount ?? 0,
                            ChildCount = details.ChildCount ?? 0,
                            PetCount = details.PetCount ?? 0,
                            ScrapingDate = scrapingDate
                        };

                        // kamervoorzieningen: alleen een nieuwe set vastleggen als de set van deze kamer gewijzigd is.
                        HashSet<string> currentRoomAmenities = room.Amenities.ToHashSet();
                        HashSet<string>? previousRoomAmenities = latestRoomAmenitySets.GetValueOrDefault((candidate.SourceId, room.SourceRoomId ?? ""));
                        if (currentRoomAmenities.Count > 0 && (previousRoomAmenities == null || !previousRoomAmenities.SetEquals(currentRoomAmenities)))
                        {
                            foreach (string amenity in currentRoomAmenities)
                            {
                                newRoomAmenities += 1;
                                roomRow.AccommodationRoomAmenities.Add(new AccommodationRoomAmenity { AmenityValue = amenity, ScrapingDate = scrapingDate });
                            }
                            newRoomAmenitySets += 1;
                        }
                        db.AccommodationRoom.Add(roomRow);
                        newRooms += 1;
                    }
                }

                // accommodatie-brede voorzieningen: alleen een nieuwe set vastleggen als de set gewijzigd is
                HashSet<string> currentAmenities = details.Amenities.ToHashSet();
                HashSet<string>? previousAmenities = latestAmenitySets.GetValueOrDefault(candidate.SourceId);
                if (currentAmenities.Count > 0 && (previousAmenities == null || !previousAmenities.SetEquals(currentAmenities)))
                {
                    foreach (string amenity in currentAmenities)
                    {
                        newAmenities += 1;
                        db.AccommodationAmenity.Add(new AccommodationAmenity { AccommodationListing = listing, AmenityValue = amenity, ScrapingDate = scrapingDate });
                    }
                    newAmenitySets += 1;
                }

                int rowsBefore = availabilityRows.Count;
                // beschikbaarheid: dagen zonder datum, beschikbaarheid of minimaal aantal nachten kunnen niet opgeslagen worden (verplichte kolommen)
                foreach (Availability day in item.Availability)
                {
                    if (day.AvailabilityDate == null || day.IsAvailable == null || day.MinLengthOfStay == null)
                    {
                        continue;
                    }

                    availabilityRows.Add(new AccommodationAvailability
                    {
                        AccommodationListing = listing,
                        AvailabilityDate = day.AvailabilityDate.Value,
                        IsAvailable = day.IsAvailable.Value,
                        MinNights = day.MinLengthOfStay.Value,
                        MaxNights = day.MaxLengthOfStay, // null bij Booking.com
                        ScrapingDate = scrapingDate
                    });
                }
                if (availabilityRows.Count > rowsBefore)
                {
                    listingsWithAvailability += 1;
                }
            }
            db.AccommodationAvailability.AddRange(availabilityRows);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
            logger.LogDebug("Batch saved: {Accommodations} accommodations, {NewListings} new or changed listings, {NewRooms} rooms ({NewRoomAmenities} room amenities), {NewReviews} new or changed reviews, {NewAmenitySets} listings with new or changed amenities ({NewAmenities} amenities), {Rows} availability days",
                batch.Count, newListings, newRooms, newRoomAmenities, newReviews, newAmenitySets, newAmenities, availabilityRows.Count);

            // opgeslagen aantallen van deze batch optellen bij de statistieken van het platform
            stats.NewListingVersionsCount += newListings;
            stats.UnchangedListingsCount += unchangedListings;
            stats.SkippedAlreadyScrapedCount += skippedAlreadyScraped;
            stats.NewReviewsCount += newReviews;
            stats.NewRoomsCount += newRooms;
            stats.NewAmenitySetsCount += newAmenitySets;
            stats.NewAmenitiesCount += newAmenities;
            stats.NewRoomAmenitiesCount += newRoomAmenities;
            stats.AvailabilityRowsCount += availabilityRows.Count;
            stats.ListingsWithAvailabilityCount += listingsWithAvailability;
            stats.NewRoomAmenitySetsCount += newRoomAmenitySets;
        }

        // SourceIds van de listings van dit platform die op de scrapedatum al zijn opgeslagen (herkenbaar aan beschikbaarheid met die scrapedatum)
        public async Task<HashSet<string>> GetAlreadyScrapedSourceIdsAsync(int platformId, DateOnly scrapingDate, CancellationToken ct)
        {
            List<string> alreadyScrapedToday = await db.AccommodationAvailability
               .Where(a => a.ScrapingDate == scrapingDate && a.AccommodationListing.PlatformId == platformId)
               .Select(a => a.AccommodationListing.SourceId)
               .Distinct()
               .ToListAsync(ct);

            return alreadyScrapedToday.ToHashSet(); // HashSet gebruiken omdat ScrapeOrchestrator.cs deze methode gebruikt om elke listing in de lijst te controleren, wat sneller is met een HashSet dan een normale lijst
        }
    }
}


