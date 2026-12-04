using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Globalization;
using Toeristenscraper.Analytics.Calculations;
using Toeristenscraper.Analytics.DbServices;
using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;
using Microsoft.AspNetCore.Mvc.Rendering;
using Toeristenscraper.Data.Entities;

namespace Toeristenscraper.Web.Pages
{
    // testpagina om de drie kerninzichten met een gekozen filter te tonen
    public class IndexModel : PageModel
    {
        private readonly AvailabilityDbService _dbService;

        public IndexModel(AvailabilityDbService dbService)
        {
            _dbService = dbService;
        }


        public DateOnly FirstScrapingDate { get; set; }
        public int ObservationOffsetDays { get; set; }
        public DateOnly FirstObservedNight { get; set; } // eerste nacht met een observatie voor het gekozen platform
        public DateOnly LatestScrapingDate { get; set; }
       
        // filter komt uit de querystring van het formulier (method="get")
        [BindProperty(SupportsGet = true)]
        public InsightFilter Filter { get; set; } = new InsightFilter();
        public List<Platform> Platforms { get; set; } = new List<Platform>();
        private static readonly CultureInfo Dutch = new CultureInfo("nl-NL");
        public bool HasData { get; set; }
        public List<string> RegionNames { get; set; } = new List<string>();
        public List<SelectListItem> GroupByOptions { get; set; } = new List<SelectListItem>();
        public TotalOccupancyDTO? Total { get; set; }
        public List<RegionOccupancyDTO> PerRegion { get; set; } = new List<RegionOccupancyDTO>();
        public List<MonthOccupancyDTO> PerMonth { get; set; } = new List<MonthOccupancyDTO>();
        public InsightMetadata? Metadata { get; set; }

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
            FirstObservedNight = FirstScrapingDate.AddDays(ObservationOffsetDays);

            // standaardperiode bij de eerste keer openen: de laatste 30 dagen tot en met de laatste run
            if (Filter.FromDate == default)
            {
                Filter.FromDate = latestScrapingDate.Value.AddDays(-30);
            }
            if (Filter.ToDate == default)
            {
                Filter.ToDate = latestScrapingDate.Value;
            }

            // periode binnen de nachten met een observatie houden
            if (Filter.FromDate < FirstObservedNight)
            {
                Filter.FromDate = FirstObservedNight;
            }
            if (Filter.ToDate > LatestScrapingDate)
            {
                Filter.ToDate = LatestScrapingDate;
            }

            // gebiedsnamen voor de keuzelijst, een naam die op dit niveau niet bestaat wordt genegeerd
            RegionNames = await _dbService.GetRegionNamesAsync(Filter.RegionLevel);
            if (Filter.RegionName != null && !RegionNames.Contains(Filter.RegionName))
            {
                Filter.RegionName = null;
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
        }

        // bezettingsgraad als percentage, of een streepje als er geen data is
        public string FormatRate(decimal? rate)
        {
            if (rate == null)
            {
                return "-";
            }
            return rate.Value.ToString("P1");
        }

        // platformnaam bij een id, voor de tabel per gebied
        public string GetPlatformName(int platformId)
        {
            foreach (Platform platform in Platforms)
            {
                if (platform.PlatformId == platformId)
                {
                    return platform.PlatformName;
                }
            }
            return platformId.ToString();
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
    }
}