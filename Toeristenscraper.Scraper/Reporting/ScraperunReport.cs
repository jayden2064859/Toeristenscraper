namespace Toeristenscraper.Scraper.Reporting
{
    public class ScrapeRunReport
    {
        public Guid RunId { get; set; }
        public DateTime StartTime { get; set; }
        public TimeSpan Duration { get; set; }
        public List<PlatformRunStats> Platforms { get; set; } = new List<PlatformRunStats>();
        public string Status
        {
            get
            {
                int failedPlatforms = 0;
                bool errorOccurred = false;
                foreach (PlatformRunStats platform in Platforms)
                {
                    if (platform.IsFailed)
                    {
                        failedPlatforms += 1;
                    }
                    if (platform.FailedTilesCount > 0 || platform.MaxDepthTileNames.Count > 0)
                    {
                        errorOccurred = true;
                    }
                }

                if (failedPlatforms == Platforms.Count)
                {
                    // een scrape-run wordt alleen als 'Failed' gezien als beide platforms gestopt zijn tijdens de run
                    return "Failed";
                }
                if (failedPlatforms > 0 || errorOccurred)
                {
                    // een scrape-run wordt als PartiallyFailed gezien als er minstens 1 platform gestopt is,  wanneer er minstens 1 gehele tegel tijdens discovery mislukt is, of wanneer tijdens discovery minstens 1 tegel op maximale diepte is gekomen (en dus niet volledig is doorzocht)
                    return "PartiallyFailed";
                }
                // een scrape-run is succeeded wanneer er geen platforms gestopt zijn en geen individuele tegels mislukt zijn tijdens discovery. Losse listings mogen falen, die worden individueel overgeslagen en wordt afgehandeld met Polly.
                return "Succeeded";
            }
        }

        public void LogSummary(ILogger logger)
        {
            if (Status == "Failed")
            {
                logger.LogError("Scrape-run {RunId} completed: {Status} (duration {Duration:hh\\:mm\\:ss})", RunId, Status, Duration);
            }
            else if (Status == "PartiallyFailed")
            {
                logger.LogWarning("Scrape-run {RunId} completed: {Status} (duration {Duration:hh\\:mm\\:ss})", RunId, Status, Duration);
            }
            else
            {
                logger.LogInformation("Scrape-run {RunId} completed: {Status} (duration {Duration:hh\\:mm\\:ss})", RunId, Status, Duration);
            }

            // gestopte platforms, mislukte tegels en tegels op max depth worden afgeleid uit de stats per platform
            List<string> stoppedPlatforms = new List<string>();
            List<string> failedTiles = new List<string>();
            List<string> maxDepthTiles = new List<string>();
            
            foreach (PlatformRunStats platform in Platforms)
            {
                if (platform.Stopped)
                {
                    stoppedPlatforms.Add(platform.PlatformName + " (" + platform.StopReason + ")");
                }
                foreach (string tileName in platform.FailedTileNames)
                {
                    failedTiles.Add(platform.PlatformName + "/" + tileName);
                }
                foreach (string tileName in platform.MaxDepthTileNames)
                {
                    maxDepthTiles.Add(platform.PlatformName + "/" + tileName);
                }
            }

            string stopped = "None";
            if (stoppedPlatforms.Count > 0)
            {
                stopped = string.Join(", ", stoppedPlatforms);
            }
            string failedTilesStr = "None";
            if (failedTiles.Count > 0)
            {
                failedTilesStr = string.Join(", ", failedTiles);
            }
            string maxDepthTilesStr = "None";
            if (maxDepthTiles.Count > 0)
            {
                maxDepthTilesStr = string.Join(", ", maxDepthTiles);
            }
            logger.LogInformation("Stopped platforms: {Stopped}, Failed tiles: {FailedTiles}, Incomplete tiles (max depth): {MaxDepthTiles}", stopped, failedTilesStr, maxDepthTilesStr);
        }
    }
}

