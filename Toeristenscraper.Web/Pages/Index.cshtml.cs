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
        private static readonly CultureInfo Dutch = new CultureInfo("nl-NL");

        public IndexModel(AvailabilityDbService dbService, RegionBoundaryDbService boundaryService, IMemoryCache cache)
        {
            _dbService = dbService;
            _boundaryService = boundaryService;
            _cache = cache;
        }

        // filter komt uit de querystring van het formulier (method="get")
        [BindProperty(SupportsGet = true)]
        public InsightFilter Filter { get; set; } = new InsightFilter();

        public bool HasData { get; set; }
        public DateOnly FirstScrapingDate { get; set; }
        public DateOnly LatestScrapingDate { get; set; }
        public DateOnly MinDate { get; set; } // vroegste nacht die gekozen kan worden
        public DateOnly MaxDate { get; set; } // laatste nacht die gekozen kan worden
        public DateOnly RealisedMinDate { get; set; } // vroegste nacht met een observatie, voor het wisselen naar gerealiseerde bezetting in de browser
        public int ObservationOffsetDays { get; set; }
        public string ObservationOffsetText { get; set; } = string.Empty;

        public List<Platform> Platforms { get; set; } = new List<Platform>();
        public List<SelectListItem> RegionOptions { get; set; } = new List<SelectListItem>();
        public List<SelectListItem> GroupByOptions { get; set; } = new List<SelectListItem>();

        public TotalOccupancyDTO? Total { get; set; }
        public List<RegionOccupancyDTO> PerRegion { get; set; } = new List<RegionOccupancyDTO>();
        public List<MonthOccupancyDTO> PerMonth { get; set; } = new List<MonthOccupancyDTO>();
        public InsightMetadata? Metadata { get; set; }

        public string MapData { get; set; } = string.Empty;
        public string PointData { get; set; } = "[]";
        public string MonthData { get; set; } = "[]";
        public string CsvContext { get; set; } = "[]";

        // laadt de pagina: periode en keuzelijsten bepalen, dagtellingen ophalen en daaruit de inzichten, de kaart en de CSV-gegevens maken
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

            await SetObservationOffsetAsync();
            RealisedMinDate = FirstScrapingDate.AddDays(ObservationOffsetDays);

            if (Filter.InsightType == InsightType.ForwardBookings)
            {
                await SetForwardBookingPeriodAsync();
            }
            else
            {
                SetRealisedPeriod();
            }

            await SetRegionOptionsAsync();

            List<AccommodationDayCountDTO> dayCounts = await GetCachedDayCountsAsync();
            Total = OccupancyCalculator.CalculateTotal(dayCounts);
            PerRegion = OccupancyCalculator.CalculatePerRegion(dayCounts, Filter.GroupByRegionLevel);
            PerMonth = OccupancyCalculator.CalculatePerMonth(dayCounts);
            Metadata = new InsightMetadata(Filter, dayCounts, ObservationOffsetDays);

            List<string[]> months = new List<string[]>();
            foreach (MonthOccupancyDTO month in PerMonth)
            {
                months.Add(new string[] { GetMonthKey(month.Year, month.Month), FormatMonth(month.Year, month.Month) });
            }
            MonthData = JsonSerializer.Serialize(months);
            CsvContext = BuildCsvContext();
            MapData = await BuildMapDataAsync(dayCounts);
            PointData = await BuildPointDataAsync(dayCounts);
        }

        // alle accommodaties van één verhuurder in heel Nederland, los van de filters, voor het zoeken op KvK-nummer
        public async Task<JsonResult> OnGetKvkAsync(string kvk)
        {
            List<Platform> platforms = await _dbService.GetPlatformsAsync();
            Dictionary<int, string> platformNames = platforms.ToDictionary(p => p.PlatformId, p => p.PlatformName);
            Dictionary<string, int> kvkCounts = await _dbService.GetKvkCountsAsync();

            List<AccommodationPointDTO> points = await _dbService.GetPointsAsync(new InsightFilter(), kvk);
            List<object?[]> rows = points.Select(p => CreatePointRow(p, null, platformNames[p.PlatformId], kvkCounts)).ToList();
            return new JsonResult(rows);
        }

        // observatiemoment voor de i-tekst. Bij alle platforms wordt elk platform apart berekend en daarna samengevoegd,
        // het grootste observatiemoment bepaalt de vroegste nacht in de datumkiezer, zodat elk platform vanaf die nacht data heeft
        private async Task SetObservationOffsetAsync()
        {
            if (Filter.PlatformId != null)
            {
                ObservationOffsetDays = await _dbService.GetObservationOffsetDaysAsync(Filter.PlatformId.Value);
                ObservationOffsetText = "observatiemoment " + ObservationOffsetDays + " dagen vóór de nacht";
                return;
            }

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

        // gerealiseerde bezetting: nachten vanaf de eerste nacht met een observatie tot en met de laatste scrapedag, standaard de laatste 30 dagen
        private void SetRealisedPeriod()
        {
            MinDate = RealisedMinDate;
            MaxDate = LatestScrapingDate;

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

        // vooruitboekingen: nachten vanaf de peildatum tot een jaar vooruit, standaard de komende 30 dagen
        // de peildatum is altijd een scrapedag, standaard de laatste
        private async Task SetForwardBookingPeriodAsync()
        {
            DateOnly requestedDate = Filter.ReferenceDate ?? LatestScrapingDate;
            if (requestedDate > LatestScrapingDate)
            {
                requestedDate = LatestScrapingDate;
            }
            DateOnly? referenceDate = await _dbService.GetLatestScrapingDateOnOrBeforeAsync(requestedDate);
            Filter.ReferenceDate = referenceDate ?? FirstScrapingDate;

            MinDate = Filter.ReferenceDate.Value;
            MaxDate = Filter.ReferenceDate.Value.AddDays(365);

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

        // keuzelijsten voor gebiedsnaam en 'Opdelen per'. De keuzelijst bevat alle gebieden uit de referentietabel, ook zonder data,
        // en opdelen kan alleen op hetzelfde of een kleiner niveau dan het gekozen gebiedsniveau
        private async Task SetRegionOptionsAsync()
        {
            Dictionary<string, Geometry> boundaries = await _boundaryService.GetBoundariesAsync(Filter.RegionLevel);

            if (Filter.RegionName != null && !boundaries.ContainsKey(Filter.RegionName))
            {
                Filter.RegionName = null;
                ModelState.Remove("Filter.RegionName"); 
            }
            foreach (string regionName in boundaries.Keys.OrderBy(k => k))
            {
                RegionOptions.Add(new SelectListItem(RegionKey.GetFullRegionNameForUI(regionName), regionName));
            }

            if (Filter.GroupByRegionLevel > Filter.RegionLevel)
            {
                Filter.GroupByRegionLevel = Filter.RegionLevel;
                ModelState.Remove("Filter.GroupByRegionLevel"); 
            }
            foreach (RegionLevel level in Enum.GetValues<RegionLevel>())
            {
                if (level <= Filter.RegionLevel)
                {
                    GroupByOptions.Add(new SelectListItem(GetRegionLevelName(level), ((int)level).ToString()));
                }
            }

        }

        // dagtellingen voor de gekozen filters, bewaard tot er een nieuwe scrapedag is, zodat teruggaan naar een eerder bekeken inzicht direct is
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

        // dagtellingen van het gekozen platform, of bij alle platforms per platform opgehaald en samengevoegd omdat elk platform een eigen observatiemoment heeft
        private async Task<List<AccommodationDayCountDTO>> LoadDayCountsAsync()
        {
            if (Filter.PlatformId != null)
            {
                return await _dbService.GetDayCountsAsync(Filter);
            }

            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            foreach (Platform platform in Platforms)
            {
                Filter.PlatformId = platform.PlatformId; // tijdelijk, zodat de query per platform werkt
                dayCounts.AddRange(await _dbService.GetDayCountsAsync(Filter));
            }
            Filter.PlatformId = null;
            return dayCounts;
        }

        // de filters waarmee berekend is, als kolommen in de CSV, zodat een export herleidbaar blijft
        private string BuildCsvContext()
        {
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
            return JsonSerializer.Serialize(csvContext);
        }

        // GeoJSON voor de kaart: de gebieden uit 'Per gebied' gekleurd, de gebieden zonder data binnen de selectie grijs, en bij een gekozen gebied ook de rand daarvan en de buren
        private async Task<string> BuildMapDataAsync(List<AccommodationDayCountDTO> dayCounts)
        {
            List<object> features = new List<object>();
            Dictionary<string, Dictionary<string, object?[]>> perRegionPerMonth = CalculatePerRegionPerMonth(dayCounts);

            // per gebied alleen de woonplaatsen met listings, zodat een deels gescrapete gemeente niet over de hele oppervlakte gekleurd wordt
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

            Dictionary<string, Geometry> cityBoundaries = await _boundaryService.GetBoundariesAsync(RegionLevel.City);
            foreach (RegionOccupancyDTO region in PerRegion)
            {
                string key = GetRegionKey(region);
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
                string label = region.RegionName + " " + FormatRate(region.OccupancyRate);
                features.Add(CreateFeature(geometry, "area", key, label, GetRegionTooltip(region), region.OccupancyRate, region.AccommodationCount,
                    FormatNumber(region.OccupiedDays, "N0"), perRegionPerMonth.GetValueOrDefault(key)));
            }

            // alle gebieden binnen de selectie ook als transparant vlak onder de gekleurde vlakken, zodat elk gebied te vinden en aan te klikken is
            // een gebied met data is alleen gekleurd over de woonplaatsen met listings, de rest (bijv Ulestraten in Meerssen) valt zo ook onder een klikbaar vlak
            // niet op het niveau Nederland met opdeling per woonplaats, dat zouden ongeveer 2.500 vormen zijn
            bool allCitiesOfNetherlands = Filter.RegionName == null && Filter.GroupByRegionLevel == RegionLevel.City;
            if (!allCitiesOfNetherlands)
            {
                HashSet<string> keysWithData = PerRegion.Select(r => GetRegionKey(r)).ToHashSet();
                Dictionary<string, Geometry> groupBoundaries = await _boundaryService.GetBoundariesAsync(Filter.GroupByRegionLevel);
                List<string> keysInSelection = await _boundaryService.GetRegionKeysWithinAsync(Filter.GroupByRegionLevel, Filter.RegionLevel, Filter.RegionName);

                foreach (string key in keysInSelection)
                {
                    Geometry? geometry = groupBoundaries.GetValueOrDefault(key);
                    if (geometry == null)
                    {
                        continue;
                    }

                    string name = RegionKey.GetFullRegionNameForUI(key);
                    string tooltip = name + ": geen scrapedata";
                    if (keysWithData.Contains(key))
                    {
                        // een woonplaats met data is al helemaal gekleurd, daar is geen vlak eronder nodig
                        if (Filter.GroupByRegionLevel == RegionLevel.City)
                        {
                            continue;
                        }
                        tooltip = name + ": geen scrapedata";
                    }
                    features.Add(CreateFeature(geometry, "empty", key, name, tooltip, null, 0, "", null));
                }
            }

            if (Filter.RegionName != null)
            {
                Dictionary<string, Geometry> levelBoundaries = await _boundaryService.GetBoundariesAsync(Filter.RegionLevel);

                Geometry? selectedGeometry = levelBoundaries.GetValueOrDefault(Filter.RegionName);
                if (selectedGeometry != null)
                {
                    string selectedName = RegionKey.GetFullRegionNameForUI(Filter.RegionName);
                    features.Add(CreateFeature(selectedGeometry, "selected", Filter.RegionName, selectedName, selectedName, null, 0, "", null));
                }
            }

            JsonSerializerOptions jsonOptions = new JsonSerializerOptions();
            jsonOptions.Converters.Add(new GeoJsonConverterFactory()); // zet de vormen van NetTopologySuite om naar GeoJSON
            return JsonSerializer.Serialize(new { type = "FeatureCollection", features = features }, jsonOptions);
        }

        // per gebied per maand: bezettingsgraad, aantal accommodaties, label en tooltip voor de slider op de kaart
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
                    string key = GetRegionKey(region);
                    if (!result.ContainsKey(key))
                    {
                        result[key] = new Dictionary<string, object?[]>();
                    }
                    string label = region.RegionName + " " + FormatRate(region.OccupancyRate);
                    result[key][monthKey] = new object?[] { region.OccupancyRate, region.AccommodationCount, label, GetRegionTooltip(region) };
                }
            }
            return result;
        }

        // de bolletjes voor de kaart: per accommodatie met observaties in de periode een korte rij (zie CreatePointRow)
        // locaties veranderen alleen na een nieuwe run, daarom bewaard per platform en gebied
        private async Task<string> BuildPointDataAsync(List<AccommodationDayCountDTO> dayCounts)
        {
            Dictionary<string, AccommodationOccupancyDTO> occupancyPerAccommodation = OccupancyCalculator
                .CalculateOccupancyPerAccommodation(dayCounts)
                .ToDictionary(a => a.PlatformId + "|" + a.SourceId);
            Dictionary<int, string> platformNames = Platforms.ToDictionary(p => p.PlatformId, p => p.PlatformName);
            Dictionary<string, int> kvkCounts = await _dbService.GetKvkCountsAsync();

            string pointsKey = "points|" + Filter.PlatformId + "|" + Filter.RegionLevel + "|" + Filter.RegionName + "|" + LatestScrapingDate;
            List<AccommodationPointDTO>? points = _cache.Get<List<AccommodationPointDTO>>(pointsKey);
            if (points == null)
            {
                points = await _dbService.GetPointsAsync(Filter);
                _cache.Set(pointsKey, points, TimeSpan.FromHours(6));
            }

            List<object?[]> rows = new List<object?[]>();
            foreach (AccommodationPointDTO point in points)
            {
                AccommodationOccupancyDTO? occupancy = occupancyPerAccommodation.GetValueOrDefault(point.PlatformId + "|" + point.SourceId);
                if (occupancy == null)
                {
                    continue;
                }
                rows.Add(CreatePointRow(point, occupancy, platformNames[point.PlatformId], kvkCounts));
            }
            return JsonSerializer.Serialize(rows);
        }

        // één bolletje als korte rij: breedte, lengte, bezetting %, bezette nachten, exact (1) of benaderd (0), titel, url, platform,
        // aantal reviews, reviewscore, KvK-nummer, registratienummer, het aantal accommodaties met dit KvK-nummer, de woonplaats en adresregel. Zonder bezetting voor een accommodatie buiten de selectie
        private static object?[] CreatePointRow(AccommodationPointDTO point, AccommodationOccupancyDTO? occupancy, string platformName, Dictionary<string, int> kvkCounts)
        {
            decimal? rate = null;
            int? nights = null;
            if (occupancy != null)
            {
                rate = Math.Round(occupancy.OccupancyRate * 100);
                nights = occupancy.OccupiedDays;
            }

            int exact = 0;
            if (point.IsExactLocation)
            {
                exact = 1;
            }

            int? kvkCount = null;
            if (point.KVKNumber != null)
            {
                kvkCount = kvkCounts.GetValueOrDefault(point.KVKNumber);
            }

            return new object?[] { Math.Round(point.Latitude, 5), Math.Round(point.Longitude, 5), rate, nights, exact,
                point.Title ?? "", point.URL ?? "", platformName, point.ReviewCount, point.AverageReviewScore, point.KVKNumber, point.RegistrationNumber, kvkCount, point.City, point.Address };
        }

        // één vlak op de kaart: de vorm uit PostGIS, met de gegevens voor kleur, label, tooltip en klik
        private static object CreateFeature(Geometry geometry, string kind, string key, string label, string tooltip, decimal? rate, int count, string nights, object? months)
        {
            return new
            {
                type = "Feature",
                geometry = geometry,
                properties = new { kind, key, label, tooltip, rate, count, nights, months, labelPoint = GetLabelPoint(geometry) }
            };
        }

        // labelpunt binnen het grootste stuk van een vlak, zodat het label bij een gebied uit meerdere stukken op het grootste stuk staat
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

        // sleutel van een gebied uit 'Per gebied', bij woonplaatsen 'woonplaats|gemeente'
        private static string GetRegionKey(RegionOccupancyDTO region)
        {
            if (region.Municipality != null)
            {
                return RegionKey.CreateRegionKey(region.RegionName, region.Municipality);
            }
            return region.RegionName;
        }

        // sleutel van het gebied van een rij op het niveau van 'Opdelen per', gelijk aan GetRegionKey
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

        // tooltip van een gebied op de kaart
        private string GetRegionTooltip(RegionOccupancyDTO region)
        {
            return FormatRegion(region) + ": " + FormatRate(region.OccupancyRate) + " van " + region.AccommodationCount + " accommodaties";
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

        // bezettingsgraad als percentage, of een streepje als er geen data is ('P1' vermenigvuldigt met 100, bijv 0.555 wordt 55,5%)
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
    }
}