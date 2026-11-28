using System;
using System.Collections.Generic;
using TraficDense;

// Console tests of the pure rules (no game needed). Exit code 1 if any check fails.
public static class TrafficTests
{
    private static int pass, fail;

    private static void Check(bool ok, string what)
    {
        if (ok) pass++; else { fail++; Console.WriteLine("FAIL " + what); }
    }

    private static bool Near(float a, float b) { return Math.Abs(a - b) < .01f; }

    public static int Main()
    {
        Clock(); Roads(); Areas(); HowMany(); What(); Where();
        Console.WriteLine("TESTS " + pass + " ok, " + fail + " failure(s)");
        return fail == 0 ? 0 : 1;
    }

    private static void Clock()
    {
        Check(Near(TrafficRules.Clock(8f, false), 1f) && Near(TrafficRules.Clock(18f, false), 1f), "peak at 8h and 18h on weekdays");
        Check(TrafficRules.Clock(3f, false) < .25f, "3 a.m. almost empty");
        Check(TrafficRules.Clock(8f, true) < TrafficRules.Clock(8f, false), "Saturday morning quieter");
        Check(Near(TrafficRules.Clock(24f, false), TrafficRules.Clock(0f, false)) && Near(TrafficRules.Clock(-1f, false), TrafficRules.Clock(23f, false)), "hour wraps around midnight");
        Check(TrafficRules.Rush(8f, false) && TrafficRules.Rush(17.5f, false) && !TrafficRules.Rush(8f, true) && !TrafficRules.Rush(12f, false), "rush hour on weekdays only");
    }

    private static void Roads()
    {
        Check(TrafficRules.Classify("Del Perro Fwy") == RoadKind.Freeway, "Fwy");
        Check(TrafficRules.Classify("Great Ocean Hwy") == RoadKind.Highway, "Hwy");
        Check(TrafficRules.Classify("Vespucci Blvd") == RoadKind.Avenue, "Blvd");
        Check(TrafficRules.Classify("Senora Rd") == RoadKind.Rural, "Rd");
        Check(TrafficRules.Classify("Grove St") == RoadKind.Street && TrafficRules.Classify(null) == RoadKind.Street, "street by default");
        Check(TrafficRules.LimitKmh(RoadKind.Freeway) == 105 && TrafficRules.LimitKmh(RoadKind.Street) == 48, "Human Traffic AI speed limits");
    }

    private static void Areas()
    {
        Check(TrafficRules.AreaOf("DOWNT") == Area.Core && TrafficRules.AreaOf("downt") == Area.Core, "downtown");
        Check(TrafficRules.AreaOf("STRAW") == Area.Urban, "Strawberry is urban");
        Check(TrafficRules.AreaOf("SANDY") == Area.Town, "Sandy Shores is a town");
        Check(TrafficRules.AreaOf("MTCHIL") == Area.Wild, "Mount Chiliad is wild");
        Check(TrafficRules.AreaOf("") == Area.Suburb, "unknown zone = suburb");
    }

    private static void HowMany()
    {
        Check(Near(TrafficRules.FpsFactor(30f, 18f, 28f), 1f) && Near(TrafficRules.FpsFactor(18f, 18f, 28f), 0f) && Near(TrafficRules.FpsFactor(23f, 18f, 28f), .5f), "linear FPS back-off");
        Check(Near(TrafficRules.FpsFactor(20f, 25f, 25f), 0f) && Near(TrafficRules.FpsFactor(26f, 25f, 25f), 1f), "equal FPS bounds");
        Check(TrafficRules.Wanted(40, 1f, Area.Core, RoadKind.Street, 0f, 1f) == 40, "downtown peak");
        Check(TrafficRules.Wanted(40, 1f, Area.Wild, RoadKind.Freeway, 0f, 1f) == 32, "freeway through the country keeps traffic");
        Check(TrafficRules.Wanted(40, 1f, Area.Wild, RoadKind.Street, 0f, 1f) == 6, "remote track");
        Check(TrafficRules.Wanted(40, 1f, Area.Core, RoadKind.Street, 1f, 1f) == 35, "rain -12 %");
        Check(TrafficRules.Wanted(40, 1f, Area.Core, RoadKind.Street, 0f, 0f) == 0, "FPS too low = nothing");
        Check(TrafficRules.ToSpawn(40, 30, 2, 8) == 6 && TrafficRules.ToSpawn(40, 45, 0, 8) == 0 && TrafficRules.ToSpawn(40, 10, 8, 8) == 0, "fills the gap under the pending cap");
    }

    private static void What()
    {
        Check(TrafficRules.ChooseKind(2f, false, RoadKind.Freeway, .1) == Pick.Truck && TrafficRules.ChooseKind(2f, false, RoadKind.Freeway, .5) == Pick.Ambient, "trucks on freeways at night");
        Check(TrafficRules.ChooseKind(2f, false, RoadKind.Street, .1) == Pick.Ambient, "no trucks in town at night");
        Check(TrafficRules.ChooseKind(10f, false, RoadKind.Street, .05) == Pick.Van && TrafficRules.ChooseKind(10f, false, RoadKind.Street, .12) == Pick.Truck && TrafficRules.ChooseKind(10f, false, RoadKind.Street, .5) == Pick.Ambient, "weekday deliveries");
        Check(TrafficRules.ChooseKind(10f, false, RoadKind.Freeway, .18) == Pick.Truck, "more heavy trucks on freeways");
        Check(TrafficRules.ChooseKind(10f, true, RoadKind.Street, .02) == Pick.Van && TrafficRules.ChooseKind(10f, true, RoadKind.Street, .05) == Pick.Ambient, "few deliveries at the weekend");
        Check(TrafficRules.PassengerChance(8f, false) < TrafficRules.PassengerChance(20f, true), "alone on the commute, in company on Saturday night");
        float free = TrafficRules.StartSpeedMs(RoadKind.Freeway, false, 0f, 0);
        Check(Near(free, 105f * .94f / 3.6f), "free-flowing freeway speed");
        Check(TrafficRules.StartSpeedMs(RoadKind.Freeway, true, 0f, 0) < free * .65f, "rush-hour jam");
        Check(TrafficRules.StartSpeedMs(RoadKind.Freeway, false, 1f, 0) < free, "rain slows traffic");
        Check(TrafficRules.PickWeighted(new List<int> { 5, 0, 5 }, .5) == 1, "rarely copied model favoured");
        Check(TrafficRules.PickWeighted(new List<int>(), .5) == -1 && TrafficRules.PickWeighted(new List<int> { 0, 0 }, 1.0) == 1, "empty list and max roll");
        float wild = TrafficRules.Dirt(Area.Wild, 0f, .5), city = TrafficRules.Dirt(Area.Core, 0f, .5);
        Check(wild > city && TrafficRules.Dirt(Area.Wild, 1f, 1) <= 15f && TrafficRules.Dirt(Area.Core, 0f, 0) >= 0f, "country dirt > city dirt, bounded");
    }

    private static void Where()
    {
        Check(!TrafficRules.SpawnDistanceOk(150f, true, 110f, 175f, 235f) && TrafficRules.SpawnDistanceOk(150f, false, 110f, 175f, 235f), "visible only from far away");
        Check(!TrafficRules.SpawnDistanceOk(300f, false, 110f, 175f, 235f) && !TrafficRules.SpawnDistanceOk(90f, false, 110f, 175f, 235f), "out of bounds");
        float x, y;
        TrafficRules.Rotate(0f, 1f, 90f, out x, out y);
        Check(Near(x, -1f) && Near(y, 0f), "rotation 90 = west");
        TrafficRules.RightOf(0f, out x, out y);
        Check(Near(x, 1f) && Near(y, 0f), "facing north, right is east");
        TrafficRules.RightOf(90f, out x, out y);
        Check(Near(x, 0f) && Near(y, 1f), "facing west, right is north");
        Check(TrafficRules.Decide(80f, false, 1000, 95f, 300f, 50000) == Fate.Release, "close = handed back to the game");
        Check(TrafficRules.Decide(320f, false, 1000, 95f, 300f, 50000) == Fate.Remove && TrafficRules.Decide(320f, true, 1000, 95f, 300f, 50000) == Fate.Keep, "far and hidden = removed, never in view");
        Check(TrafficRules.Decide(150f, false, 60000, 95f, 300f, 50000) == Fate.Remove && TrafficRules.Decide(150f, true, 60000, 95f, 300f, 50000) == Fate.Release, "too old");
        Check(TrafficRules.Decide(150f, true, 1000, 95f, 300f, 50000) == Fate.Keep, "still on its way");
    }
}
