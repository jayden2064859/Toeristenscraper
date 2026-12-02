
using Polly.CircuitBreaker;
using System.Net;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.SourceAbstraction;

namespace Toeristenscraper.Scraper.Discovery
{
    // hier komt de logica van de bounding-box scrape-strategie: Zoekgebied definieren met neLat, neLon, swLat en swLon.
    // dit gehele gebied wordt verdeeld in tiles, die elk apart gescraped worden.

    // 1) Een bounding box wordt gedefinieerd met neLat, neLon, swLat en swLon.
    // 2) Deze bounding box van het gehele scrapegebied wordt als argument in de request van de API-operatie meegegeven. 
    // 3) Als de het resultatenlimiet bereikt is , wordt de bounding box verdeeld in 4 tiles (2x2) door het midden van de originele bounding box te berekenen.
    //    Dit wordt gedaan door het midden van de breedte- en lengtegraad van de originele bounding-box te berekenen
    // 4) Deze opgesplitste tiles worden vervolgens op dezelfde manier apart gescraped. Een tegel stopt met verder opsplitsen in een van deze 2 scenario's:
    //    a) het aantal resultaten is onder de max limiet, waardoor er geen reden is om verder op te splitsen, of
    //    b) maximaal ingestelde diepte van opsplitsing is bereikt (zodat een tegel niet oneindig op kan splitsen waardoor de scraper vastloopt)
    //       wanneer maximale diepte is bereikt, wordt de volledige resultatenset alsnog opgehaald voor die tegel, maar wordt de tegel niet verder opgesplitst (en wordt vervolgens als onvolledig gemeld)

    public class TileAlgorithm(ILogger<TileAlgorithm> logger) 
    {
        public async Task<(IReadOnlyList<DiscoveredAccommodation>, List<Tile>, List<Tile>)> DiscoverAsync(IAccommodationSource source, ScrapeArea area, int maxDepth, CancellationToken ct)
        {
            List<DiscoveredAccommodation> foundAccommodations = new List<DiscoveredAccommodation>();

            // queue starten voor individuele tiles die gescraped moeten worden (aantal tiles is afhankelijk van de response van de vorige payload)
            Queue<Tile> queue = new Queue<Tile>();

            // eerste tile die doorzocht wordt is de volledige bounding-box, ongesplitst
            queue.Enqueue(new Tile(area.NeLat, area.NeLng, area.SwLat, area.SwLng, "T", 0));
            var failedTiles = new List<Tile>();
            var maxDepthTiles = new List<Tile>(); // lijst van tegels die niet verder opgesplitst worden (maxDepth bereikt), maar waarvan wel de volledige resultatenlijst opgehaald moet worden

            while (queue.Count > 0)
            {
                Tile tile = queue.Dequeue();
                TileSearchResult result;
                try
                {
                    result = await source.SearchTileAsync(tile, ct);
                }
                catch (BrokenCircuitException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (ex is HttpRequestException httpException && httpException.StatusCode == HttpStatusCode.NotFound)
                    {
                        throw;
                    }
                    // eerste mislukte poging van een tegel (na 4 mislukte requests in totaal). 
                    // er wordt nog 1 keer een request geprobeerd, achteraan in de queue
                    if (tile.Attempts == 0)
                    {
                        logger.LogWarning("{Platform}: tile {Area}/{TileName} failed, retrying once at the end of the queue (Error: {Error})",
                            source.PlatformName, area.Name, tile.Name, ex.Message);
                        await Task.Delay(TimeSpan.FromSeconds(5), ct);
                        queue.Enqueue(tile with { Attempts = 1 });
                        continue;

                    }
                    if (ex is HttpRequestException || ex is GraphQLErrorException)
                    {
                        logger.LogWarning("{Platform}: tile {Area}/{TileName} (depth {Depth}) on {Platform} skipped: {Error}", 
                            source.PlatformName, area.Name, tile.Name, tile.Depth, source.PlatformName, ex.Message);
                    }
                    else
                    {
                        logger.LogWarning(ex, "{Platform}: tile {Area}/{TileName} (depth {Depth}) on {Platform} skipped (unexpected error)",
                            source.PlatformName, area.Name, tile.Name, tile.Depth, source.PlatformName);
                    }
                    failedTiles.Add(tile);
                    continue;   // door met de volgende tegel in de queue
                }

                // loggen op welk tegelniveau momenteel gescraped wordt
                logger.LogDebug("{Platform}: tile {Area}/{TileName} (depth {Depth}): limit reached = {LimitReached}, count: {ListingsCount}",
                source.PlatformName, area.Name, tile.Name, tile.Depth, result.LimitReached, result.Accommodations.Count());

                if (result.LimitReached == false)
                {
                    // lijst van accommodaties (parsed data voor het datamodel) teruggeven wanneer een response onder de resultatenlimiet zit 
                    foundAccommodations.AddRange(result.Accommodations);
                }
                else if (result.LimitReached == true && tile.Depth < maxDepth)
                {
                    // tegel opsplitsen en de vier kwadranten achteraan in de wachtrij zetten
                    IReadOnlyList<Tile> quadrants = SplitTile(tile);
                    foreach (var quadrant in quadrants)
                    {
                        queue.Enqueue(quadrant);
                    }
                }
                else // wanneer een tegel nog steeds de resultatenlimiet bereikt en op maximale depth zit. 
                {
                    logger.LogWarning("{Platform}: Tile {Area}/{TileName} at max depth ({MaxDepth}) still exceeding total results limit, {Count} listings received", source.PlatformName, area.Name, tile.Name, tile.Depth, result.Accommodations.Count());
                    foundAccommodations.AddRange(result.Accommodations);
                    maxDepthTiles.Add(tile); 
                }
            }

            return (foundAccommodations, failedTiles, maxDepthTiles);
        }


        // methode voor het splitsen van een tegel in vier kwadranten
        public static IReadOnlyList<Tile> SplitTile(Tile tile)
        {
            double midLat = (tile.NeLat + tile.SwLat) / 2;
            double midLng = (tile.NeLng + tile.SwLng) / 2;

            // rechtsboven (noordoost)
            Tile quadrant1 = new Tile(
                tile.NeLat,
                tile.NeLng,
                midLat,
                midLng,
                tile.Name + "-NE",
                tile.Depth + 1);

            // linksboven (noordwest)
            Tile quadrant2 = new Tile(
                tile.NeLat,
                midLng,
                midLat,
                tile.SwLng,
                tile.Name + "-NW",
                tile.Depth + 1);

            // rechtsonder (zuidoost)
            Tile quadrant3 = new Tile(
                midLat,
                tile.NeLng,
                tile.SwLat,
                midLng,
                tile.Name + "-SE",
                tile.Depth + 1);

            // linksonder (zuidwest)
            Tile quadrant4 = new Tile(
                midLat,
                midLng,
                tile.SwLat,
                tile.SwLng,
                tile.Name + "-SW",
                tile.Depth + 1);

            return new List<Tile> { quadrant1, quadrant2, quadrant3, quadrant4 };
        }
    }

}

