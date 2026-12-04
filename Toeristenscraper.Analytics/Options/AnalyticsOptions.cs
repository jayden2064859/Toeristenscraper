using System;
using System.Collections.Generic;
using System.Text;

namespace Toeristenscraper.Analytics.Options
{
    // instellingen voor de analyse, ingelezen uit de sectie "Analytics" in appsettings.json van het Web-project
    public class AnalyticsOptions
    {
        // observatiemoment per platform: hoeveel dagen vóór de nacht de beschikbaarheid wordt gebruikt (sleutel = PlatformName)
        public Dictionary<string, int> ObservationOffsetDays { get; set; } = new Dictionary<string, int>();

        // geeft het observatiemoment van een platform, of een fout als dat platform niet is ingesteld
        public int GetObservationOffsetDays(string platformName)
        {
            if (!ObservationOffsetDays.TryGetValue(platformName, out int offsetDays))
            {
                throw new InvalidOperationException($"Geen observatiemoment ingesteld voor platform '{platformName}' in Analytics:ObservationOffsetDays");
            }
            return offsetDays;
        }
    }
}