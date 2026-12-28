namespace EarthMap.Core
{
    /// <summary>
    /// EA-0206 (decision 0150): what the water of a salt lake is in the game, which has fresh water and the sea's and nothing
    /// between. A lake with less than half the sea's salt (17 g/l), before the canals and dams of the 20th century, is fresh water,
    /// with a lake's plants and fish: lake fish lived in nearly all of them. A saltier one is salt water in which nothing of the sea
    /// lives. The Caspian and the lagoons with the sea's own life are as the sea. The data (terrain.bin, the lake outlines, the works
    /// of 1318) only say "salt", so the lakes that are not very salty are listed here by a box round each; decision 0150 has the
    /// numbers and sources.
    /// </summary>
    public static class SaltLakes
    {
        /// <summary>EarthParams.SaltLakeRules of a new world.</summary>
        public const int RulesVersion = 1;

        public enum Water { Salt, Fresh, Sea }

        // south, north, west, east; the first box that holds a place counts
        static readonly (string Name, double South, double North, double West, double East, Water Water)[] Lakes =
        {
            ("Texcoco, Xaltocan and Zumpango", 19.3, 20.1, -99.25, -98.8, Water.Fresh),
            ("Hachirogata", 39.8, 40.1, 139.9, 140.15, Water.Fresh),
            ("Balkhash", 44.7, 47.0, 73.2, 79.3, Water.Fresh),
            ("Alakol and Sasykkol", 45.6, 46.9, 80.3, 82.4, Water.Fresh),
            ("Issyk-Kul", 42.1, 42.9, 76.0, 78.5, Water.Fresh),
            ("Qinghai", 36.5, 37.3, 99.5, 100.9, Water.Fresh),
            ("Bosten", 41.7, 42.2, 86.6, 87.5, Water.Fresh),
            ("Ulungur", 46.8, 47.5, 87.0, 87.6, Water.Fresh),
            ("Achit", 49.3, 49.7, 90.2, 90.9, Water.Fresh),
            ("Khar-Us", 47.7, 48.5, 91.8, 92.8, Water.Fresh),
            ("Khar", 47.6, 48.4, 92.9, 93.6, Water.Fresh),
            ("Khyargas and Airag", 48.8, 49.5, 92.8, 93.9, Water.Fresh),
            ("Buun Tsagaan", 45.4, 45.8, 98.8, 99.5, Water.Fresh),
            ("Orog", 44.9, 45.2, 100.5, 101.0, Water.Fresh),
            ("Kushmurun", 52.4, 53.0, 64.4, 65.2, Water.Fresh),
            ("Sarygamysh, which the Amu Darya filled", 41.5, 42.4, 56.9, 58.1, Water.Fresh),
            ("the marshes of lower Mesopotamia", 30.5, 31.8, 46.2, 48.2, Water.Fresh),
            ("Manchar", 26.2, 26.6, 67.4, 67.95, Water.Fresh),
            ("Turkana", 2.3, 4.8, 35.7, 36.75, Water.Fresh),
            ("Abaya and Chamo", 5.6, 6.8, 37.3, 38.2, Water.Fresh),
            ("Vistula Lagoon", 54.2, 54.8, 19.2, 20.6, Water.Fresh),
            ("Pyramid", 39.8, 40.25, -119.75, -119.35, Water.Fresh),
            ("Walker", 38.5, 38.9, -118.85, -118.6, Water.Fresh),
            ("Goose", 41.65, 42.2, -120.6, -120.25, Water.Fresh),
            ("Malheur", 43.15, 43.45, -119.0, -118.5, Water.Fresh),
            ("Etang Saumatre", 18.4, 18.75, -72.2, -71.8, Water.Fresh),
            ("Lagoa Mirim", -33.7, -31.8, -54.0, -52.5, Water.Fresh),
            ("Musters and Colhue Huapi", -45.8, -45.0, -69.6, -68.3, Water.Fresh),
            ("Cardiel", -49.15, -48.6, -71.5, -70.9, Water.Fresh),
            // salt in terrain.bin only because their names begin like Lake Van's (tools/bake_earth.py)
            ("Vandmtor", 62.0, 62.5, 65.4, 66.2, Water.Fresh),
            ("Vandekerckhove", 56.9, 57.2, -101.8, -101.0, Water.Fresh),
            ("Vanasse", 61.7, 61.95, -75.9, -75.3, Water.Fresh),
            ("Vansjo", 59.3, 59.5, 10.6, 11.1, Water.Fresh),
            ("Kara-Bogaz-Gol, the Caspian's brine bay", 40.5, 42.6, 52.95, 54.8, Water.Salt),
            ("Caspian", 36.0, 47.6, 46.5, 55.6, Water.Sea),
            ("Laguna Madre", 23.7, 27.7, -98.0, -97.1, Water.Sea),
            ("Manzala", 31.0, 31.6, 31.6, 32.5, Water.Sea),
        };

        /// <summary>The water of the salt lake at this place.</summary>
        public static Water At(double lat, double lon)
        {
            foreach (var l in Lakes)
                if (lat >= l.South && lat <= l.North && lon >= l.West && lon <= l.East) return l.Water;
            return Water.Salt;
        }
    }
}