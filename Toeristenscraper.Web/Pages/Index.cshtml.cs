using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using NetTopologySuite.Operation.Union;
using System.Globalization;
using System.Text.Json;
using Toeristenscraper.Analytics.Calculations;
using Toeristenscraper.Analytics.DbServices;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Data.Entities;

namespace Toeristenscraper.Web.Pages
{
    // pagina met de kaart en de drie kerninzichten voor de gekozen filters
    public class IndexModel : PageModel
    {
        private readonly AvailabilityDbService _dbService;
        private readonly RegionBoundaryDbService _boundaryService;
        private readonly IMemoryCache _cache;

        public IndexModel(AvailabilityDbService dbService, RegionBoundaryDbService boundaryService, IMemoryCache cache)
        {
            _dbService = dbService;
            _boundaryService = boundaryService;
            _cache = cache;
        }

        public DateOnly FirstScrapingDate { get; set; }
        public int ObservationOffsetDays { get; set; }
        public DateOnly MinDate { get; set; } // vroegste nacht die gekozen kan worden
        public DateOnly RealisedMinDate { get; set; } // vroegste nacht met een observatie, voor het wisselen naar gerealiseerde bezetting in de browser
        public DateOnly MaxDate { get; set; } // laatste nacht die gekozen kan worden
        public DateOnly LatestScrapingDate { get; set; }

        // filter komt uit de querystring van het formulier (method="get")
        [BindProperty(SupportsGet = true)]
        public InsightFilter Filter { get; set; } = new InsightFilter();
        public List<Platform> Platforms { get; set; } = new List<Platform>();
        private static readonly CultureInfo Dutch = new CultureInfo("nl-NL");
        public bool HasData { get; set; }
        public string ObservationOffsetText { get; set; } = string.Empty; // observatiemoment voor de metadata, bij alle platforms per platform
        public List<string> RegionNames { get; set; } = new List<string>();
        public List<SelectListItem> RegionOptions { get; set; } = new List<SelectListItem>(); // keuzelijst gebied: de waarde is de naam of sleutel, de tekst is wat de gebruiker ziet
        public List<SelectListItem> GroupByOptions { get; set; } = new List<SelectListItem>();
        public TotalOccupancyDTO? Total { get; set; }
        public List<RegionOccupancyDTO> PerRegion { get; set; } = new List<RegionOccupancyDTO>();
        public List<MonthOccupancyDTO> PerMonth { get; set; } = new List<MonthOccupancyDTO>();
        public InsightMetadata? Metadata { get; set; }
        public string PointData { get; set; } = "[]"; // locaties van de accommodaties voor de kaart
        public string MapData { get; set; } = string.Empty; // GeoJSON voor de kaart
        public string MonthData { get; set; } = "[]"; // maanden voor de slider
        public string CsvContext { get; set; } = "[]"; // de berekende filters voor de CSV-download: [kolomnaam, waarde]
        public async Task OnGetAsync()
        {
            Platforms = await _dbService.GetPlatformsAsync();

            DateOnly? latestScrapingDate = await _dbService.GetLatestScrapingDateAsync();
            if (latestScrapingDate == null)
            {
                HasData = false;
                return;
            }

            HasData = true;
            LatestScrapingDate = latestScrapingDate.Value;
            DateOnly? firstScrapingDate = await _dbService.GetFirstScrapingDateAsync();
            FirstScrapingDate = firstScrapingDate!.Value; // er is data, dus nooit null

            // het observatiemoment voor de i-tekst. Bij alle platforms is elk platform apart berekend met zijn eigen moment en daarna samengevoegd
            // het grootste observatiemoment bepaalt de vroegste nacht in de datumkiezer, zodat elk platform vanaf die nacht data heeft
            if (Filter.PlatformId != null)
            {
                ObservationOffsetDays = await _dbService.GetObservationOffsetDaysAsync(Filter.PlatformId.Value);
                ObservationOffsetText = "observatiemoment " + ObservationOffsetDays + " dagen vóór de nacht";
            }
            else
            {
                List<string> platformTexts = new List<string>();
                foreach (Platform platform in Platforms)
                {
                    int offsetDays = await _dbService.GetObservationOffsetDaysAsync(platform.PlatformId);
                    if (offsetDays > ObservationOffsetDays)
                    {
                        ObservationOffsetDays = offsetDays;
                    }
                    platformTexts.Add(platform.PlatformName + " met observatiemoment " + offsetDays + " dagen vóór de nacht");
                }
                ObservationOffsetText = "samengevoegd uit " + string.Join(" en ", platformTexts);
            }
            RealisedMinDate = FirstScrapingDate.AddDays(ObservationOffsetDays);

            if (Filter.InsightType == InsightType.ForwardBookings)
            {
                await SetForwardBookingPeriodAsync();
            }
            else
            {
                SetRealisedPeriod();
            }

            // gebiedsnamen voor de keuzelijst, een naam die op dit niveau niet bestaat wordt genegeerd
            RegionNames = await _dbService.GetRegionNamesAsync(Filter.RegionLevel);
            if (Filter.RegionName != null && !RegionNames.Contains(Filter.RegionName))
            {
                Filter.RegionName = null;
            }

            // bij woonplaatsen is de waarde 'woonplaats|gemeente', op het scherm 'woonplaats (gemeente)'
            foreach (string regionName in RegionNames)
            {
                RegionOptions.Add(new SelectListItem(RegionKey.GetFullRegionNameForUI(regionName), regionName));
            }

            // opdelen kan alleen in hetzelfde of een kleiner niveau dan het gekozen gebiedsniveau
            if (Filter.GroupByRegionLevel > Filter.RegionLevel)
            {
                Filter.GroupByRegionLevel = Filter.RegionLevel;
            }
            foreach (RegionLevel level in Enum.GetValues<RegionLevel>())
            {
                if (level <= Filter.RegionLevel)
                {
                    GroupByOptions.Add(new SelectListItem(GetRegionLevelName(level), ((int)level).ToString()));
                }
            }

            List<AccommodationDayCountDTO> dayCounts = await GetCachedDayCountsAsync();

            Total = OccupancyCalculator.CalculateTotal(dayCounts);
            PerRegion = OccupancyCalculator.CalculatePerRegion(dayCounts, Filter.GroupByRegionLevel);
            PerMonth = OccupancyCalculator.CalculatePerMonth(dayCounts);

            // maanden voor de slider op de kaart
            List<string[]> months = new List<string[]>();
            foreach (MonthOccupancyDTO month in PerMonth)
            {
                months.Add(new string[] { GetMonthKey(month.Year, month.Month), FormatMonth(month.Year, month.Month) });
            }
            MonthData = JsonSerializer.Serialize(months);

            // de filters waarmee berekend is, als kolommen in de CSV, zodat een export herleidbaar blijft
            string insightType = "Gerealiseerde bezetting";
            string referenceDate = "";
            if (Filter.InsightType == InsightType.ForwardBookings)
            {
                insightType = "Vooruitboekingen";
                referenceDate = Filter.ReferenceDate?.ToString("yyyy-MM-dd") ?? "";
            }

            string platformName = "Alle platforms";
            foreach (Platform platform in Platforms)
            {
                if (platform.PlatformId == Filter.PlatformId)
                {
                    platformName = platform.PlatformName;
                }
            }

            string region = "Alle gebieden";
            if (Filter.RegionName != null)
            {
                region = RegionKey.GetFullRegionNameForUI(Filter.RegionName);
            }

            List<string[]> csvContext = new List<string[]>
            {
                new string[] { "Soort inzicht", insightType },
                new string[] { "Platform", platformName },
                new string[] { "Peildatum", referenceDate },
                new string[] { "Gebiedsniveau", GetRegionLevelName(Filter.RegionLevel) },
                new string[] { "Gebied", region },
                new string[] { "Van", Filter.FromDate.ToString("yyyy-MM-dd") },
                new string[] { "Tot en met", Filter.ToDate.ToString("yyyy-MM-dd") }
            };
            CsvContext = JsonSerializer.Serialize(csvContext);

            Metadata = new InsightMetadata(Filter, dayCounts, ObservationOffsetDays);
            MapData = await BuildMapDataAsync(dayCounts);
            PointData = await BuildPointDataAsync(dayCounts);
        }

        // gerealiseerde bezetting: nachten vanaf de eerste nacht met een observatie tot en met de laatste scrapedag
        private void SetRealisedPeriod()
        {
            MinDate = RealisedMinDate;
            MaxDate = LatestScrapingDate;

            // standaardperiode: de laatste 30 dagen tot en met de laatste run
            if (Filter.FromDate == default)
            {
                Filter.FromDate = LatestScrapingDate.AddDays(-30);
            }
            if (Filter.ToDate == default)
            {
                Filter.ToDate = LatestScrapingDate;
            }
            KeepPeriodWithinLimits();
        }

        // vooruitboekingen: nachten vanaf de peildatum tot een jaar vooruit, zoals bekend op de peildatum
        private async Task SetForwardBookingPeriodAsync()
        {
            // standaard de laatste scrapedag, en nooit een dag zonder scrape
            DateOnly requestedDate = Filter.ReferenceDate ?? LatestScrapingDate;
            if (requestedDate > LatestScrapingDate)
            {
                requestedDate = LatestScrapingDate;
            }
            DateOnly? referenceDate = await _dbService.GetLatestScrapingDateOnOrBeforeAsync(requestedDate);
            Filter.ReferenceDate = referenceDate ?? FirstScrapingDate;

            MinDate = Filter.ReferenceDate.Value;
            MaxDate = Filter.ReferenceDate.Value.AddDays(365);

            // standaardperiode: de komende 30 dagen vanaf de peildatum
            if (Filter.FromDate == default)
            {
                Filter.FromDate = MinDate;
            }
            if (Filter.ToDate == default)
            {
                Filter.ToDate = MinDate.AddDays(30);
            }
            KeepPeriodWithinLimits();
        }
        // periode binnen de grenzen van het gekozen inzicht houden
        private void KeepPeriodWithinLimits()
        {
            if (Filter.FromDate < MinDate)
            {
                Filter.FromDate = MinDate;
            }
            if (Filter.ToDate > MaxDate)
            {
                Filter.ToDate = MaxDate;
            }
            if (Filter.ToDate < Filter.FromDate)
            {
                Filter.ToDate = Filter.FromDate;
            }
        }

        // dagtellingen voor de gekozen filters, bewaard tot er een nieuwe scrapedag is
        // zo is teruggaan naar een eerder bekeken inzicht direct, zonder de zware telling opnieuw te doen
        // 'Opdelen per' zit niet in de sleutel, want de dagtellingen zijn voor elke opdeling hetzelfde
        private async Task<List<AccommodationDayCountDTO>> GetCachedDayCountsAsync()
        {
            string referenceDate = "";
            if (Filter.InsightType == InsightType.ForwardBookings)
            {
                referenceDate = Filter.ReferenceDate?.ToString("yyyy-MM-dd") ?? "";
            }

            string cacheKey = "dayCounts|" + Filter.InsightType + "|" + Filter.PlatformId + "|" + referenceDate + "|"
                + Filter.RegionLevel + "|" + Filter.RegionName + "|" + Filter.FromDate + "|" + Filter.ToDate + "|" + LatestScrapingDate;

            List<AccommodationDayCountDTO>? cached = _cache.Get<List<AccommodationDayCountDTO>>(cacheKey);
            if (cached != null)
            {
                return cached;
            }

            List<AccommodationDayCountDTO> dayCounts = await LoadDayCountsAsync();
            _cache.Set(cacheKey, dayCounts, TimeSpan.FromHours(6));
            return dayCounts;
        }

        // dagtellingen van het gekozen platform, of bij alle platforms per platform opgehaald en samengevoegd
        // per platform omdat elk platform een eigen observatiemoment heeft. Een accommodatie blijft uniek door PlatformId en SourceId
        private async Task<List<AccommodationDayCountDTO>> LoadDayCountsAsync()
        {
            if (Filter.PlatformId != null)
            {
                return await _dbService.GetDayCountsAsync(Filter);
            }

            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            foreach (Platform platform in Platforms)
            {
                Filter.PlatformId = platform.PlatformId; // tijdelijk, zodat de bestaande query per platform werkt
                dayCounts.AddRange(await _dbService.GetDayCountsAsync(Filter));
            }
            Filter.PlatformId = null; // terug naar alle platforms, voor de keuzelijst en de metadata
            return dayCounts;
        }

        // één vlak op de kaart: de vorm uit PostGIS, met de gegevens die de kaart nodig heeft voor kleur, label, infovak en klik
        private static object CreateFeature(Geometry geometry, string kind, string key, string label, string tooltip, decimal? rate, int count, string nights, object? months)
        {
            var feature = new
            {
                type = "Feature",
                geometry = geometry,
                properties = new { kind, key, label, tooltip, rate, count, nights, months, labelPoint = GetLabelPoint(geometry) }
            };
            return feature;
        }

        // labelpunt binnen het grootste stuk van een vlak, zodat het percentage bij een gebied uit meerdere stukken op het grootste stuk staat
        private static double[] GetLabelPoint(Geometry geometry)
        {
            Geometry largest = geometry.GetGeometryN(0);
            for (int i = 1; i < geometry.NumGeometries; i++)
            {
                if (geometry.GetGeometryN(i).Area > largest.Area)
                {
                    largest = geometry.GetGeometryN(i);
                }
            }
            Point point = largest.InteriorPoint;
            return new double[] { Math.Round(point.Y, 5), Math.Round(point.X, 5) }; // [breedte, lengte] zoals Leaflet verwacht
        }

        // bezettingsgraad als percentage, of een streepje als er geen data is
        // deze methode vermenigvuldigt met 100 en zet er een procentteken achter (met 'P1'), bijv 0.555 wordt 55.5%
        public string FormatRate(decimal? rate)
        {
            if (rate == null)
            {
                return "-";
            }
            return rate.Value.ToString("P1", Dutch);
        }

        // getal in Nederlandse notatie, of een streepje als er geen waarde is
        public string FormatNumber(decimal? number, string format)
        {
            if (number == null)
            {
                return "-";
            }
            return number.Value.ToString(format, Dutch);
        }

        // gebiedsnaam voor de tabel, bij woonplaatsen met de gemeente erachter, behalve binnen één gekozen gemeente
        public string FormatRegion(RegionOccupancyDTO region)
        {
            if (region.Municipality == null || (Filter.RegionLevel == RegionLevel.Municipality && Filter.RegionName != null))
            {
                return region.RegionName;
            }
            return region.RegionName + " (" + region.Municipality + ")";
        }

        public string FormatMonth(int year, int month)
        {
            return new DateOnly(year, month, 1).ToString("MMMM yyyy", Dutch);
        }

        public string FormatDate(DateOnly? date)
        {
            if (date == null)
            {
                return "-";
            }
            return date.Value.ToString("d MMMM yyyy", Dutch);
        }

        public string FormatDateTime(DateTime dateTime)
        {
            return dateTime.ToString("d MMMM yyyy HH:mm", Dutch);
        }

        private string GetRegionLevelName(RegionLevel level)
        {
            if (level == RegionLevel.City)
            {
                return "Woonplaats";
            }
            else if (level == RegionLevel.Municipality)
            {
                return "Gemeente";
            }
            return "Provincie";
        }

        // sleutel van het gebied van een rij op het niveau van 'Opdelen per', zoals in de tabel 'Per gebied'
        private string GetGroupKey(AccommodationDayCountDTO row)
        {
            if (Filter.GroupByRegionLevel == RegionLevel.City)
            {
                return RegionKey.CreateRegionKey(row.City!, row.Municipality!);
            }
            else if (Filter.GroupByRegionLevel == RegionLevel.Municipality)
            {
                return row.Municipality!;
            }
            return row.Province!;
        }

        // sleutel van een maand, dezelfde in de slider en in de cijfers per vlak
        private static string GetMonthKey(int year, int month)
        {
            return year + "-" + month.ToString("00");
        }

        // per gebied per maand: bezettingsgraad, aantal accommodaties, label en tooltip, voor de slider op de kaart
        // per maand dezelfde berekening als de tabel 'Per gebied', alleen met de rijen van die maand
        private Dictionary<string, Dictionary<string, object?[]>> CalculatePerRegionPerMonth(List<AccommodationDayCountDTO> dayCounts)
        {
            Dictionary<string, Dictionary<string, object?[]>> result = new Dictionary<string, Dictionary<string, object?[]>>();
            foreach (MonthOccupancyDTO month in PerMonth)
            {
                List<AccommodationDayCountDTO> monthRows = dayCounts.Where(r => r.Year == month.Year && r.Month == month.Month).ToList();
                string monthKey = GetMonthKey(month.Year, month.Month);

                foreach (RegionOccupancyDTO region in OccupancyCalculator.CalculatePerRegion(monthRows, Filter.GroupByRegionLevel))
                {
                    string key = region.RegionName;
                    if (region.Municipality != null)
                    {
                        key = RegionKey.CreateRegionKey(region.RegionName, region.Municipality);
                    }
                    if (!result.ContainsKey(key))
                    {
                        result[key] = new Dictionary<string, object?[]>();
                    }

                    string label = region.RegionName + " " + FormatRate(region.OccupancyRate);
                    string tooltip = FormatRegion(region) + ": " + FormatRate(region.OccupancyRate) + " van " + region.AccommodationCount + " accommodaties";
                    result[key][monthKey] = new object?[] { region.OccupancyRate, region.AccommodationCount, label, tooltip };
                }
            }
            return result;
        }

        // GeoJSON voor de kaart: de gebieden uit 'Per gebied' gekleurd, en bij een gekozen gebied ook de rand daarvan en de buren in grijs
        private async Task<string> BuildMapDataAsync(List<AccommodationDayCountDTO> dayCounts)
        {
            List<object> features = new List<object>();

            Dictionary<string, Dictionary<string, object?[]>> perRegionPerMonth = CalculatePerRegionPerMonth(dayCounts);

            // per gebied van 'Opdelen per' de woonplaatsen waar listings van zijn. Alleen die woonplaatsen worden gekleurd,
            // zodat een deels gescrapete gemeente niet over de hele oppervlakte gekleurd wordt
            Dictionary<string, HashSet<string>> citiesPerRegion = new Dictionary<string, HashSet<string>>();
            foreach (AccommodationDayCountDTO row in dayCounts)
            {
                if (row.City == null || row.Municipality == null || row.Province == null)
                {
                    continue;
                }

                string regionKey = GetGroupKey(row);
                if (!citiesPerRegion.ContainsKey(regionKey))
                {
                    citiesPerRegion[regionKey] = new HashSet<string>();
                }
                citiesPerRegion[regionKey].Add(RegionKey.CreateRegionKey(row.City, row.Municipality));
            }

            // 1. de gebieden uit de tabel 'Per gebied', als samenvoeging van hun woonplaatsen met data
            Dictionary<string, Geometry> cityBoundaries = await _boundaryService.GetBoundariesAsync(RegionLevel.City);
            foreach (RegionOccupancyDTO region in PerRegion)
            {
                string key = region.RegionName;
                if (region.Municipality != null)
                {
                    key = RegionKey.CreateRegionKey(region.RegionName, region.Municipality);
                }

                HashSet<string>? cityKeys = citiesPerRegion.GetValueOrDefault(key);
                if (cityKeys == null) // bijv 'Onbekend', daar bestaat geen vorm van
                {
                    continue;
                }

                List<Geometry> cityShapes = new List<Geometry>();
                foreach (string cityKey in cityKeys)
                {
                    Geometry? cityShape = cityBoundaries.GetValueOrDefault(cityKey);
                    if (cityShape != null)
                    {
                        cityShapes.Add(cityShape);
                    }
                }
                if (cityShapes.Count == 0)
                {
                    continue;
                }
                Geometry geometry = UnaryUnionOp.Union(cityShapes);

                string tooltip = FormatRegion(region) + ": " + FormatRate(region.OccupancyRate) + " van " + region.AccommodationCount + " accommodaties";
                string label = region.RegionName + " " + FormatRate(region.OccupancyRate); // kort label op het vlak zelf
                features.Add(CreateFeature(geometry, "area", key, label, tooltip, region.OccupancyRate, region.AccommodationCount, FormatNumber(region.OccupiedDays, "N0"), perRegionPerMonth.GetValueOrDefault(key)));
            }

            // 2. bij een gekozen gebied: de rand van dat gebied en de buren op hetzelfde niveau
            if (Filter.RegionName != null)
            {
                Dictionary<string, Geometry> levelBoundaries = await _boundaryService.GetBoundariesAsync(Filter.RegionLevel);

                Geometry? selectedGeometry = levelBoundaries.GetValueOrDefault(Filter.RegionName);
                if (selectedGeometry != null)
                {
                    string selectedName = RegionKey.GetFullRegionNameForUI(Filter.RegionName);
                    features.Add(CreateFeature(selectedGeometry, "selected", Filter.RegionName, selectedName, selectedName, null, 0, "", null));
                }

                List<string> neighbourKeys = await _boundaryService.GetNeighbourKeysAsync(Filter.RegionLevel, Filter.RegionName);
                foreach (string neighbourKey in neighbourKeys)
                {
                    Geometry? neighbourGeometry = levelBoundaries.GetValueOrDefault(neighbourKey);
                    if (neighbourGeometry == null)
                    {
                        continue;
                    }

                    // een buur zonder listings staat niet in de keuzelijst, die is wel zichtbaar maar niet klikbaar
                    string neighbourName = RegionKey.GetFullRegionNameForUI(neighbourKey);
                    string kind = "neighbour";
                    string tooltip = neighbourName;
                    if (!RegionNames.Contains(neighbourKey))
                    {
                        kind = "neighbourNoData";
                        tooltip = neighbourName + ", geen data";
                    }
                    features.Add(CreateFeature(neighbourGeometry, kind, neighbourKey, neighbourName, tooltip, null, 0, "", null));
                }
            }

            // GeoJsonConverterFactory zet de vormen van NetTopologySuite om naar GeoJSON
            JsonSerializerOptions jsonOptions = new JsonSerializerOptions();
            jsonOptions.Converters.Add(new GeoJsonConverterFactory());

            var featureCollection = new { type = "FeatureCollection", features = features };
            return JsonSerializer.Serialize(featureCollection, jsonOptions);
        }

        // per accommodatie een korte rij: breedtegraad, lengtegraad, bezetting in procenten, bezette nachten, exact (1) of benaderd (0), titel, url, platformnaam
        private async Task<string> BuildPointDataAsync(List<AccommodationDayCountDTO> dayCounts)
        {
            Dictionary<string, AccommodationOccupancyDTO> occupancyPerAccommodation = OccupancyCalculator
                .CalculateOccupancyPerAccommodation(dayCounts)
                .ToDictionary(a => a.PlatformId + "|" + a.SourceId);

            // naam per platform, zodat de popup bij alle platforms laat zien van welk platform een accommodatie is
            Dictionary<int, string> platformNames = Platforms.ToDictionary(p => p.PlatformId, p => p.PlatformName);

            // locaties veranderen alleen na een nieuwe run, dus bewaard per platform en gebied
            string pointsKey = "points|" + Filter.PlatformId + "|" + Filter.RegionLevel + "|" + Filter.RegionName + "|" + LatestScrapingDate;
            List<AccommodationPointDTO>? points = _cache.Get<List<AccommodationPointDTO>>(pointsKey);
            if (points == null)
            {
                points = await _dbService.GetPointsAsync(Filter);
                _cache.Set(pointsKey, points, TimeSpan.FromHours(6));
            }

            List<object[]> rows = new List<object[]>();
            foreach (AccommodationPointDTO point in points)
            {
                AccommodationOccupancyDTO? occupancy = occupancyPerAccommodation.GetValueOrDefault(point.PlatformId + "|" + point.SourceId);
                if (occupancy == null) // geen observaties in de gekozen periode
                {
                    continue;
                }

                int exact = 0;
                if (point.IsExactLocation)
                {
                    exact = 1;
                }
                rows.Add(new object[] { Math.Round(point.Latitude, 5), Math.Round(point.Longitude, 5),
                    Math.Round(occupancy.OccupancyRate * 100), occupancy.OccupiedDays, exact,
                    point.Title ?? "", point.URL ?? "", platformNames[point.PlatformId] });

            }
            return JsonSerializer.Serialize(rows);
        }
    }
}