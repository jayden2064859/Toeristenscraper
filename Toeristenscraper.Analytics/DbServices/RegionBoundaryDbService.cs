using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using NetTopologySuite.Precision;
using NetTopologySuite.Simplify;
using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Data;
using Toeristenscraper.Data.Entities;

namespace Toeristenscraper.Analytics.DbServices
{
    // haalt de gebiedsgrenzen uit ref_locality_boundary op voor de kaart. Leest alleen, net als AvailabilityDbService
    public class RegionBoundaryDbService
    {
        private readonly ToeristenscraperDbContext _context;
        private readonly IMemoryCache _cache;

        // coördinaten afronden op 5 decimalen (ongeveer 1 meter), dat scheelt veel tekens in de GeoJSON
        private static readonly PrecisionModel MapPrecision = new PrecisionModel(100000);

        public RegionBoundaryDbService(ToeristenscraperDbContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // alle vormen van één gebiedsniveau, per sleutel (gemeente of provincie, bij woonplaatsen 'woonplaats|gemeente')
        // grenzen veranderen niet, dus ze worden één keer opgehaald en daarna uit het geheugen gelezen
        public async Task<Dictionary<string, Geometry>> GetBoundariesAsync(RegionLevel regionLevel)
        {
            string cacheKey = "boundaries_" + regionLevel;
            Dictionary<string, Geometry>? cachedBoundaries = _cache.Get<Dictionary<string, Geometry>>(cacheKey);
            if (cachedBoundaries != null)
            {
                return cachedBoundaries;
            }

            Dictionary<string, Geometry> boundaries = new Dictionary<string, Geometry>();

            if (regionLevel == RegionLevel.City)
            {
                // Buffer(0) fixt enkele ongeldige vormen uit de PDOK-data, anders weigert ST_Union de hele groep
                var cities = await _context.LocalityBoundary
                    .Where(b => b.City != null && b.Municipality != null)
                    .GroupBy(b => new { b.City, b.Municipality })
                    .Select(g => new { g.Key.City, g.Key.Municipality, Geom = UnaryUnionOp.Union(g.Select(b => b.Geom.Buffer(0))) })
                    .ToListAsync();

                foreach (var city in cities)
                {
                    string key = RegionKey.CreateRegionKey(city.City!, city.Municipality!);
                    boundaries[key] = SimplifyForMap(city.Geom, 0.0005);
                }
            }
            else if (regionLevel == RegionLevel.Municipality)
            {

                // alle woonplaatsen van een gemeente samengevoegd tot één vorm
                var municipalities = await _context.LocalityBoundary
                    .Where(b => b.Municipality != null)
                    .GroupBy(b => b.Municipality)
                    .Select(g => new { Name = g.Key, Geom = UnaryUnionOp.Union(g.Select(b => b.Geom.Buffer(0))) })
                    .ToListAsync();

                foreach (var municipality in municipalities)
                {
                    boundaries[municipality.Name!] = SimplifyForMap(municipality.Geom, 0.001);
                }
            }
            else
            {
                // alle woonplaatsen van een provincie samengevoegd tot één vorm, een groter gebied mag grover
                var provinces = await _context.LocalityBoundary
                    .Where(b => b.Province != null)
                    .GroupBy(b => b.Province)
                    .Select(g => new { Name = g.Key, Geom = UnaryUnionOp.Union(g.Select(b => b.Geom.Buffer(0))) })
                    .ToListAsync();

                foreach (var province in provinces)
                {
                    boundaries[province.Name!] = SimplifyForMap(province.Geom, 0.002);
                }
            }

            _cache.Set(cacheKey, boundaries);
            return boundaries;
        }

        // buren van een gebied op hetzelfde niveau: gebieden binnen 0.01 graad (ongeveer 1 km), zodat ook eilanden buren hebben
        public async Task<List<string>> GetNeighbourKeysAsync(RegionLevel regionLevel, string regionName)
        {
            List<string> neighbourKeys = new List<string>();

            if (regionLevel == RegionLevel.City)
            {
                string[] regionParts = RegionKey.SplitRegionKey(regionName);
                string cityName = regionParts[0];
                string municipalityName = regionParts[1];

                // de vorm(en) van het gekozen gebied, blijft een query zodat alles in één SQL-query wordt uitgevoerd
                IQueryable<LocalityBoundary> selected = _context.LocalityBoundary
                    .Where(b => b.City == cityName && b.Municipality == municipalityName);

                var neighbours = await _context.LocalityBoundary
                    .Where(b => b.City != null && b.Municipality != null)
                    .Where(b => !(b.City == cityName && b.Municipality == municipalityName))
                    .Where(b => selected.Any(s => s.Geom.IsWithinDistance(b.Geom, 0.01)))
                    .Select(b => new { b.City, b.Municipality })
                    .Distinct()
                    .ToListAsync();

                foreach (var neighbour in neighbours)
                {
                    neighbourKeys.Add(RegionKey.CreateRegionKey(neighbour.City!, neighbour.Municipality!));
                }
            }
            else if (regionLevel == RegionLevel.Municipality)
            {
                IQueryable<LocalityBoundary> selected = _context.LocalityBoundary
                    .Where(b => b.Municipality == regionName);

                neighbourKeys = await _context.LocalityBoundary
                    .Where(b => b.Municipality != null && b.Municipality != regionName)
                    .Where(b => selected.Any(s => s.Geom.IsWithinDistance(b.Geom, 0.01)))
                    .Select(b => b.Municipality!)
                    .Distinct()
                    .ToListAsync();
            }
            else
            {
                IQueryable<LocalityBoundary> selected = _context.LocalityBoundary
                    .Where(b => b.Province == regionName);

                neighbourKeys = await _context.LocalityBoundary
                    .Where(b => b.Province != null && b.Province != regionName)
                    .Where(b => selected.Any(s => s.Geom.IsWithinDistance(b.Geom, 0.01)))
                    .Select(b => b.Province!)
                    .Distinct()
                    .ToListAsync();
            }
            return neighbourKeys;
        }

        // vorm vereenvoudigen zonder dat buurvlakken over elkaar gaan lopen, daarna de coördinaten afronden
        private static Geometry SimplifyForMap(Geometry geometry, double tolerance)
        {
            Geometry closed = geometry.Buffer(tolerance).Buffer(-tolerance);
            Geometry simplified = TopologyPreservingSimplifier.Simplify(closed, tolerance);
            Geometry reduced = GeometryPrecisionReducer.Reduce(simplified, MapPrecision);
            return reduced;
        }
    }
}