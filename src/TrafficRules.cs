using System;
using System.Collections.Generic;

namespace TraficDense
{
    public enum RoadKind { Street, Avenue, Rural, Highway, Freeway }
    public enum Area { Core, Urban, Suburb, Town, Wild }
    public enum Pick { Ambient, Van, Truck }
    public enum Fate { Keep, Release, Remove }

    // Pure rules (no GTA types) so they can be unit tested outside the game.
    public static class TrafficRules
    {
        public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        // ------------------------------------------------------------------ clock
        // Same keypoints as Reality Engine V (Los Angeles traffic counts), so the engine traffic it scales
        // and the extra traffic placed here rise and fall together.
        private static readonly float[] WeekdayTraffic = { 0, .32f, 2, .16f, 4, .22f, 5.5f, .55f, 7, .95f, 8, 1f, 9.5f, .78f, 12, .8f, 15, .82f, 17, 1f, 18.5f, 1f, 20, .7f, 22, .5f, 24, .32f };
        private static readonly float[] WeekendTraffic = { 0, .45f, 3, .2f, 6, .25f, 9, .55f, 11, .8f, 14, .9f, 18, .85f, 21, .7f, 24, .45f };

        public static float Curve(float[] k, float hour)
        {
            hour = ((hour % 24f) + 24f) % 24f;
            for (int i = 2; i < k.Length; i += 2)
            {
                if (hour <= k[i])
                {
                    float t = (hour - k[i - 2]) / (k[i] - k[i - 2]);
                    return k[i - 1] + (k[i + 1] - k[i - 1]) * t;
                }
            }
            return k[k.Length - 1];
        }

        public static float Clock(float hour, bool weekend) { return Curve(weekend ? WeekendTraffic : WeekdayTraffic, hour); }

        // Rush hour as Human Traffic AI V5 defines it, weekdays only.
        public static bool Rush(float hour, bool weekend) { return !weekend && ((hour >= 7f && hour < 10f) || (hour >= 16f && hour < 19f)); }

        // ------------------------------------------------------------------ roads
        // Same street classes and US limits as Human Traffic AI V5 (Fwy 105 / Hwy 89 / Rd 72 / Blvd-Ave 64 / street 48 km/h).
        public static RoadKind Classify(string street)
        {
            if (string.IsNullOrEmpty(street)) return RoadKind.Street;
            string s = " " + street.ToLowerInvariant() + " ";
            if (s.Contains(" fwy ") || s.Contains("freeway")) return RoadKind.Freeway;
            if (s.Contains(" hwy ") || s.Contains("highway") || s.Contains(" route ") || s.Contains("interstate")) return RoadKind.Highway;
            if (s.Contains(" blvd ") || s.Contains("boulevard") || s.Contains(" ave ") || s.Contains("avenue") || s.Contains(" pkwy ") || s.Contains("parkway")) return RoadKind.Avenue;
            if (s.Contains(" rd ") || s.Contains(" road ") || s.Contains(" trail ")) return RoadKind.Rural;
            return RoadKind.Street;
        }

        public static int LimitKmh(RoadKind k)
        {
            switch (k)
            {
                case RoadKind.Freeway: return 105;
                case RoadKind.Highway: return 89;
                case RoadKind.Rural: return 72;
                case RoadKind.Avenue: return 64;
                default: return 48;
            }
        }

        // ------------------------------------------------------------------ areas
        // GTA zone codes (GET_NAME_OF_ZONE) grouped by how busy their streets are in real LA terms.
        private static readonly string[] CoreZones = { "DOWNT", "PBOX", "LEGSQU", "TEXTI", "SKID", "KOREAT", "ALTA", "BURTON", "VINE", "DTVINE", "ROCKF", "DELPE", "MORN", "AIRP" };
        private static readonly string[] UrbanZones = { "STRAW", "DAVIS", "CHAMH", "RANCHO", "LMESA", "CYPRE", "MIRR", "EAST_V", "HAWICK", "WVINE", "MOVIE", "RICHM", "VESP", "VCANA", "BEACH", "DELBE", "DELSOL", "MURRI", "LOSPUER", "ELYSIAN", "TERMINA", "BANNING", "STAD", "ZP_ORT" };
        private static readonly string[] SuburbZones = { "RGLEN", "CHIL", "GOLF", "EBURO", "PBLUFF", "HORS", "TATAMO", "BHAMCA", "CHU", "BANHAMC", "NOOSE", "LACT", "LDAM", "PALHIGH" };
        private static readonly string[] TownZones = { "SANDY", "GRAPES", "PALETO", "HARMO", "ALAMO", "DESRT", "HUMLAB", "JAIL", "ZQ_UAR", "SANCHIA" };

        public static Area AreaOf(string zone)
        {
            if (string.IsNullOrEmpty(zone)) return Area.Suburb;
            string z = zone.ToUpperInvariant();
            if (Array.IndexOf(CoreZones, z) >= 0) return Area.Core;
            if (Array.IndexOf(UrbanZones, z) >= 0) return Area.Urban;
            if (Array.IndexOf(SuburbZones, z) >= 0) return Area.Suburb;
            if (Array.IndexOf(TownZones, z) >= 0) return Area.Town;
            return Area.Wild;
        }

        public static float AreaFactor(Area a)
        {
            switch (a)
            {
                case Area.Core: return 1f;
                case Area.Urban: return .85f;
                case Area.Suburb: return .6f;
                case Area.Town: return .35f;
                default: return .15f;
            }
        }

        // Freeways carry through traffic even across empty country.
        public static float RoadFloor(RoadKind k)
        {
            return k == RoadKind.Freeway ? .8f : (k == RoadKind.Highway ? .45f : 0f);
        }

        // ------------------------------------------------------------------ how many
        // Smooth back-off so a weak GPU keeps its frame rate: full at fullFps and above, nothing at minFps and below.
        public static float FpsFactor(float fps, float minFps, float fullFps)
        {
            if (fullFps <= minFps) return fps >= minFps ? 1f : 0f;
            return Clamp((fps - minFps) / (fullFps - minFps), 0f, 1f);
        }

        // Moving vehicles wanted within the count radius. A little fewer trips in the rain.
        public static int Wanted(int peak, float clock, Area a, RoadKind road, float rain, float fps01)
        {
            float area = Math.Max(AreaFactor(a), RoadFloor(road));
            float w = peak * Clamp(clock, 0f, 1f) * area * (1f - .12f * Clamp(rain, 0f, 1f)) * Clamp(fps01, 0f, 1f);
            return (int)Math.Round(w);
        }

        // Fill the gap, never past the cap on cars placed but not yet handed to the game.
        public static int ToSpawn(int wanted, int counted, int pending, int maxPending)
        {
            return Math.Max(0, Math.Min(wanted - counted, maxPending - pending));
        }

        // ------------------------------------------------------------------ what
        // Weekday business hours bring delivery vans and box trucks; at night the freeways belong to trucks.
        public static Pick ChooseKind(float hour, bool weekend, RoadKind road, double roll)
        {
            bool night = hour >= 22f || hour < 5f;
            bool fast = road == RoadKind.Freeway || road == RoadKind.Highway;
            if (night) return road == RoadKind.Freeway && roll < .30 ? Pick.Truck : Pick.Ambient;
            if (!weekend && hour >= 6f && hour < 19f)
            {
                if (roll < .10) return Pick.Van;
                if (roll < (fast ? .20 : .13)) return Pick.Truck;
                return Pick.Ambient;
            }
            return weekend && hour >= 8f && hour < 18f && roll < .04 ? Pick.Van : Pick.Ambient;
        }

        // Average car occupancy (US household travel surveys): about 1.1 on the commute, 1.6 evenings and weekends.
        public static double PassengerChance(float hour, bool weekend)
        {
            if (weekend) return hour >= 10f && hour < 23f ? .38 : .22;
            if ((hour >= 6.5f && hour < 9.5f) || (hour >= 16f && hour < 19f)) return .10;
            if (hour >= 19f || hour < 1f) return .32;
            return .16;
        }

        // Speed of a car placed already rolling, in m/s, so the traffic behind it never meets a parked car.
        public static float StartSpeedMs(RoadKind road, bool rush, float rain, double roll)
        {
            float kmh = LimitKmh(road) * (.94f + .12f * (float)roll);
            if (rush) kmh *= road == RoadKind.Freeway || road == RoadKind.Highway ? .6f : .8f;
            kmh *= 1f - .18f * Clamp(rain, 0f, 1f);
            return kmh / 3.6f;
        }

        // Models already copied often get picked less, so no convoy of clones. Returns -1 when empty.
        public static int PickWeighted(IList<int> uses, double roll)
        {
            if (uses == null || uses.Count == 0) return -1;
            double total = 0;
            for (int i = 0; i < uses.Count; i++) total += 1.0 / (1 + Math.Max(0, uses[i]));
            double r = Clamp((float)roll, 0f, .9999f) * total;
            for (int i = 0; i < uses.Count; i++)
            {
                r -= 1.0 / (1 + Math.Max(0, uses[i]));
                if (r < 0) return i;
            }
            return uses.Count - 1;
        }

        // Dirt level 0-15: country dust, city grime, more after rain.
        public static float Dirt(Area a, float rain, double roll)
        {
            float b = a == Area.Wild ? 7f : (a == Area.Town ? 5f : 1.5f);
            return Clamp(b + 6f * (float)roll + 3f * Clamp(rain, 0f, 1f), 0f, 15f);
        }

        // ------------------------------------------------------------------ where / lifecycle
        // A spawn point stays hidden: out of view from minHidden, in view only beyond minVisible (it fades in).
        public static bool SpawnDistanceOk(float dist, bool visible, float minHidden, float minVisible, float max)
        {
            return dist <= max && dist >= (visible ? minVisible : minHidden);
        }

        // Rotate a 2D vector counter-clockwise (GTA headings turn the same way).
        public static void Rotate(float x, float y, float deg, out float rx, out float ry)
        {
            double a = deg * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
            rx = (float)(x * c - y * s);
            ry = (float)(x * s + y * c);
        }

        // Right-hand side of a GTA heading (0 = north, 90 = west): the lane traffic in that direction uses.
        public static void RightOf(float headingDeg, out float rx, out float ry)
        {
            double a = headingDeg * Math.PI / 180.0;
            rx = (float)Math.Cos(a);
            ry = (float)Math.Sin(a);
        }

        // A placed car is handed to the game (and to the other mods) once it is close; removed if it never came near.
        public static Fate Decide(float dist, bool onScreen, int ageMs, float releaseDist, float removeDist, int maxAgeMs)
        {
            if (dist <= releaseDist) return Fate.Release;
            if (dist >= removeDist && !onScreen) return Fate.Remove;
            if (ageMs >= maxAgeMs) return onScreen ? Fate.Release : Fate.Remove;
            return Fate.Keep;
        }
    }
}
