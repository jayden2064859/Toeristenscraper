namespace Toeristenscraper.Analytics.Models
{
    // sommige woonplaatsen hebben dezelfde naam maar liggen in een andere gemeente (bijv Oosterend op Texel en op Terschelling).
    // op woonplaatsniveau wordt een gebied daarom herkend aan woonplaats en gemeente samen, als 'woonplaats|gemeente'
    public static class RegionKey
    {
        // woonplaats en gemeente samenvoegen tot 1 sleutel, bijv 'Oosterend|Texel'
        public static string CreateRegionKey(string cityName, string municipalityName)
        {
            string uniqueRegionKey = $"{cityName}|{municipalityName}";
            return uniqueRegionKey;
        }

        // sleutel weer splitsen 
        public static string[] SplitRegionKey(string uniqueRegionKey)
        {
            string[] regionParts = uniqueRegionKey.Split('|'); // [0] = woonplaats, [1] = gemeente
            return regionParts;
        }

        // voor de UI, 'woonplaats|gemeente' wordt 'woonplaats (gemeente)'
        public static string GetFullRegionNameForUI(string uniqueRegionKey)
        {
            string[] regionParts = SplitRegionKey(uniqueRegionKey);

            if (regionParts.Length != 2)
            {
                return uniqueRegionKey;
            }

            string fullRegionName = $"{regionParts[0]} ({regionParts[1]})";
            return fullRegionName;
        }
    }
}