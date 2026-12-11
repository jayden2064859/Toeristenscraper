using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Globalization;
using Toeristenscraper.Analytics.Calculations;
using Toeristenscraper.Analytics.DbServices;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Microsoft.AspNetCore.Mvc.Rendering;
using Toeristenscraper.Data.Entities;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using System.Text.Json;
using NetTopologySuite.Operation.Union;

namespace Toeristenscraper.Web.Pages
{
    // pagina met de kaart en de drie kerninzichten voor de gekozen filters
    public class IndexModel : PageModel
    {
        private readonly AvailabilityDbService _dbService;
        private readonly RegionBoundaryDbService _boundaryService;

        public IndexModel(AvailabilityDbService dbService, RegionBoundaryDbService boundaryService)
        {
            _dbService = dbService;
            _boundaryService = boundaryService;
        }

        public DateOnly FirstScrapingDate { get; set; }
        public int ObservationOffsetDays { get; set; }
        public DateOnly MinDate { get; set; } // vroegste nacht die gekozen kan worden
        public DateOnly MaxDate { get; set; } // laatste nacht die gekozen kan worden
        public DateOnly LatestScrapingDate { get; set; }

        // filter komt uit de querystring van het formulier (method="get")
        [BindProperty(SupportsGet = true)]
        public InsightFilter Filter { get; set; } = new InsightFilter();
        public List<Platform> Platforms { get; set; } = new List<Platform>();
        private static readonly CultureInfo Dutch = new CultureInfo("nl-NL");
        public bool HasData { get; set; }
        public List<string> RegionNames { get; set; } = new List<string>();
        public List<SelectListItem> RegionOptions { get; set; } = new List<SelectListItem>(); // keuzelijst gebied: de waarde is de naam of sleutel, de tekst is wat de gebruiker ziet
        public List<SelectListItem> GroupByOptions { get; set; } = new List<SelectListItem>();
        public TotalOccupancyDTO? Total { get; set; }
        public List<RegionOccupancyDTO> PerRegion { get; set; } = new List<RegionOccupancyDTO>();
        public List<MonthOccupancyDTO> PerMonth { get; set; } = new List<MonthOccupancyDTO>();
        public InsightMetadata? Metadata { get; set; }
        public string MapData { get; set; } = string.Empty; // GeoJSON voor de kaart

        public async Task OnGetAsync()
        {
            Platforms = await _dbService.GetPlatformsAsync();

            // inzichten altijd per platform, omdat de kalenders van de platforms verschillend werken
            if (Filter.PlatformId == null && Platforms.Count > 0)
            {
                Filter.PlatformId = Platforms[0].PlatformId;
            }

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

            // de eerste nacht met een observatie ligt het observatiemoment na de eerste scrapedag
            ObservationOffsetDays = await _dbService.GetObservationOffsetDaysAsync(Filter.PlatformId!.Value);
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

            List<AccommodationDayCountDTO> dayCounts = await _dbService.GetDayCountsAsync(Filter);

            Total = OccupancyCalculator.CalculateTotal(dayCounts);
            PerRegion = OccupancyCalculator.CalculatePerRegion(dayCounts, Filter.GroupByRegionLevel);
            PerMonth = OccupancyCalculator.CalculatePerMonth(dayCounts);
            Metadata = new InsightMetadata(Filter, dayCounts, ObservationOffsetDays);
            MapData = await BuildMapDataAsync(dayCounts);
        }

        // gerealiseerde bezetting: nachten vanaf de eerste nacht met een observatie tot en met de laatste scrapedag
        private void SetRealisedPeriod()
        {
            MinDate = FirstScrapingDate.AddDays(ObservationOffsetDays);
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
        
        // één vlak op de kaart: de vorm uit PostGIS, met de gegevens die de kaart nodig heeft voor kleur, label, infovak en klik
        private static object CreateFeature(Geometry geometry, string kind, string key, string label, string tooltip, decimal? rate, int count, string nights)
        {
            var feature = new
            {
                type = "Feature",
                geometry = geometry,
                properties = new { kind, key, label, tooltip, rate, count, nights }
            };
            return feature;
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

        // GeoJSON voor de kaart: de gebieden uit 'Per gebied' gekleurd, en bij een gekozen gebied ook de rand daarvan en de buren in grijs
        private async Task<string> BuildMapDataAsync(List<AccommodationDayCountDTO> dayCounts)
        {
            List<object> features = new List<object>();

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
                features.Add(CreateFeature(geometry, "area", key, label, tooltip, region.OccupancyRate, region.AccommodationCount, FormatNumber(region.OccupiedDays, "N0")));
            }

            // 2. bij een gekozen gebied: de rand van dat gebied en de buren op hetzelfde niveau
            if (Filter.RegionName != null)
            {
                Dictionary<string, Geometry> levelBoundaries = await _boundaryService.GetBoundariesAsync(Filter.RegionLevel);

                Geometry? selectedGeometry = levelBoundaries.GetValueOrDefault(Filter.RegionName);
                if (selectedGeometry != null)
                {
                    string selectedName = RegionKey.GetFullRegionNameForUI(Filter.RegionName);
                    features.Add(CreateFeature(selectedGeometry, "selected", Filter.RegionName, selectedName, selectedName, null, 0, ""));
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
                    features.Add(CreateFeature(neighbourGeometry, kind, neighbourKey, neighbourName, tooltip, null, 0, ""));
                }
            }

            // GeoJsonConverterFactory zet de vormen van NetTopologySuite om naar GeoJSON
            JsonSerializerOptions jsonOptions = new JsonSerializerOptions();
            jsonOptions.Converters.Add(new GeoJsonConverterFactory());

            var featureCollection = new { type = "FeatureCollection", features = features };
            return JsonSerializer.Serialize(featureCollection, jsonOptions);
        }
    }
}