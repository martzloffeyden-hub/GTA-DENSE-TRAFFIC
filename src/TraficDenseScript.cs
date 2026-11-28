using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GTA;
using GTA.Chrono;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace TraficDense
{
    // Dense Traffic LS: more moving traffic than the engine budget allows, at the real rhythm of Los Angeles.
    // Cars are placed out of sight on real road nodes, already rolling, copied from the models the game streams
    // for the zone (plus vans by day and trucks on the night freeways), then handed back to the game as ordinary
    // ambient traffic, so Human Traffic AI, RealCrash, Road Law LS, Breakdown LS... treat them like any car.
    // It never calls the density natives: Reality Engine V keeps owning those, this mod only fills the gap.
    public sealed class TraficDenseScript : Script
    {
        private const string IniPath = @"scripts\TraficDense.ini";
        private const string LogPath = @"scripts\TraficDense.log";
        private const int NormalDriving = 786603;   // stops at lights, steers around cars and peds
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] Vans = { "speedo", "burrito3", "rumpo", "youga", "pony", "boxville2" };
        private static readonly string[] Trucks = { "mule", "mule2", "pounder", "benson" };
        private static readonly string[] Sedans = { "asea", "asterope", "premier", "primo", "stanier", "washington", "tailgater", "ingot", "intruder", "fugitive" };

        private sealed class Placed { public Vehicle Car; public int Born; public int FadeFrom = -1; }

        private readonly Random rng = new Random();
        private readonly List<Placed> placed = new List<Placed>();
        private readonly Dictionary<int, int> uses = new Dictionary<int, int>();
        private readonly List<int> models = new List<int>();   // ambient models driving around the player

        // ---- config
        private bool enabled = true, notify = true, pauseMissions = true, passengers = true;
        private int peak = 40, maxPending = 8, intervalMs = 700, maxAgeMs = 50000;
        private float countRadius = 160f, minHidden = 110f, minVisible = 175f, maxDist = 235f, releaseDist = 95f, removeDist = 300f;
        private float minFps = 14f, fullFps = 24f;

        // ---- state
        private int nextCount, nextSpawn, nextStats, usesResetAt, loadingHash, loadingSince;
        private int counted, wanted;
        private float fps = 30f, hour, rain;
        private bool weekend;
        private Area area = Area.Suburb;
        private RoadKind road = RoadKind.Street;
        private string paused = "";
        private int statSpawn, statRelease, statRemove;

        public TraficDenseScript()
        {
            LoadConfig();
            Tick += OnTick;
            Aborted += (s, e) => ReleaseAll();
            Log("INIT TraficDense 1.0 peak=" + peak + " pending=" + maxPending + " fps=" + minFps.ToString(Inv) + "-" + fullFps.ToString(Inv));
            if (enabled && notify) Notification.PostTicker("~b~Dense Traffic LS~s~ active: traffic follows the time of day, the district and the weather.", false);
        }

        // =================================================================== config
        private void LoadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                enabled = c.GetValue("General", "Enabled", true);
                notify = c.GetValue("General", "Notifications", true);
                pauseMissions = c.GetValue("General", "PauseDuringMissions", true);
                peak = TrafficRules.Clamp(c.GetValue("Density", "VehiclesAtPeak", 40), 0, 120);
                countRadius = TrafficRules.Clamp(F(c, "Density", "CountRadiusMeters", 160f), 60f, 300f);
                maxPending = TrafficRules.Clamp(c.GetValue("Density", "MaxPending", 8), 1, 30);
                intervalMs = TrafficRules.Clamp(c.GetValue("Density", "SpawnIntervalMs", 700), 200, 10000);
                passengers = c.GetValue("Density", "Passengers", true);
                minHidden = TrafficRules.Clamp(F(c, "Spawn", "MinHiddenMeters", 110f), 60f, 300f);
                minVisible = F(c, "Spawn", "MinVisibleMeters", 175f);
                maxDist = F(c, "Spawn", "MaxMeters", 235f);
                releaseDist = F(c, "Spawn", "ReleaseMeters", 95f);
                removeDist = F(c, "Spawn", "RemoveMeters", 300f);
                maxAgeMs = TrafficRules.Clamp(c.GetValue("Spawn", "MaxAgeSeconds", 50), 10, 300) * 1000;
                minFps = TrafficRules.Clamp(F(c, "Performance", "MinFps", 14f), 0f, 120f);
                fullFps = TrafficRules.Clamp(F(c, "Performance", "FullFps", 24f), 0f, 144f);
            }
            catch (Exception ex) { Log("CONFIG_ERROR " + ex.Message); }
            // Keep the distances consistent whatever the ini says.
            maxDist = TrafficRules.Clamp(maxDist, minHidden + 20f, 400f);
            minVisible = TrafficRules.Clamp(minVisible, minHidden, maxDist);
            removeDist = Math.Max(removeDist, maxDist + 30f);
            releaseDist = TrafficRules.Clamp(releaseDist, 20f, minHidden - 5f);
        }

        private static float F(ScriptSettings c, string s, string k, float d)
        {
            return c.GetValue<float>(s, k, d, Inv);
        }

        // =================================================================== loop
        private void OnTick(object sender, EventArgs e)
        {
            if (!enabled) return;
            float dt = Game.LastFrameTime;
            if (dt > 0f) fps += (1f / dt - fps) * .02f;
            Fade();
            int now = Game.GameTime;
            if (now < nextSpawn || Game.IsPaused) return;
            nextSpawn = now + intervalMs;
            try { Step(now); }
            catch (Exception ex) { Log("TICK_ERROR " + ex.GetType().Name + " " + ex.Message); nextSpawn = now + 3000; }
        }

        private void Step(int now)
        {
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            Vector3 at = me.Position;
            Manage(me, at, now);

            if (now >= nextStats)
            {
                if (nextStats != 0) Log("STATS " + Status());
                nextStats = now + 300000;
            }
            string why = PauseReason(me);
            if (why != paused) { Log(why.Length == 0 ? "RESUME" : "PAUSE " + why); paused = why; }
            if (why == "storm") ReleaseAll();   // Extreme Weather empties the streets: give every car back
            if (why.Length > 0) return;

            if (now >= nextCount) { Survey(me, at); nextCount = now + 1500; }
            if (now >= usesResetAt) { uses.Clear(); usesResetAt = now + 300000; }
            if (TrafficRules.ToSpawn(wanted, counted, placed.Count, maxPending) > 0 && Spawn(me, at, now)) { counted++; statSpawn++; }
        }

        private string PauseReason(Ped me)
        {
            if (Flag("LS_POPULATION_OVERRIDE")) return "storm";
            if (Game.IsCutsceneActive) return "cutscene";
            if (me.IsDead) return "dead";
            if (pauseMissions && Game.IsMissionActive) return "mission";
            if (Flag("LivingInteriors.Inside")) return "interior";
            if (me.IsInFlyingVehicle || me.IsInBoat || me.HeightAboveGround > 40f) return "air or sea";
            return "";
        }

        // Flags other scripts in the same SHVDN domain publish.
        private static bool Flag(string key)
        {
            try { object o = AppDomain.CurrentDomain.GetData(key); return o is bool && (bool)o; }
            catch { return false; }
        }

        // =================================================================== what is around
        // Counts moving traffic (any car with an NPC driver, parked ones excluded) and lists the ambient
        // models the game streamed for this zone and hour: those are the ones worth copying.
        private void Survey(Ped me, Vector3 at)
        {
            GameClockDate day = GameClock.Today;
            hour = GameClock.Hour + GameClock.Minute / 60f;
            weekend = day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday;
            rain = TrafficRules.Clamp(World.RainLevel, 0f, 1f);
            area = TrafficRules.AreaOf(Function.Call<string>(Hash.GET_NAME_OF_ZONE, at.X, at.Y, at.Z));
            road = TrafficRules.Classify(World.GetStreetName(at));
            Vehicle mine = me.CurrentVehicle;
            int n = 0;
            models.Clear();
            foreach (Vehicle v in World.GetNearbyVehicles(at, countRadius))
            {
                if (v == null || !v.Exists() || v.IsDead || (mine != null && v.Handle == mine.Handle) || !OnRoad(v)) continue;
                Ped drv = v.Driver;
                if (drv == null || !drv.Exists() || drv.IsDead || drv.IsPlayer) continue;
                n++;
                if (!v.IsPersistent && Civilian(v) && !models.Contains(v.Model.Hash)) models.Add(v.Model.Hash);
            }
            counted = n;
            wanted = TrafficRules.Wanted(peak, TrafficRules.Clock(hour, weekend), area, road, rain, TrafficRules.FpsFactor(fps, minFps, fullFps));
        }

        private static bool OnRoad(Vehicle v)
        {
            VehicleClass c = v.ClassType;
            return c != VehicleClass.Boats && c != VehicleClass.Helicopters && c != VehicleClass.Planes && c != VehicleClass.Trains && c != VehicleClass.Cycles;
        }

        // Ordinary civilian traffic only: no police, army, buses or taxis copied.
        private static bool Civilian(Vehicle v)
        {
            switch (v.ClassType)
            {
                case VehicleClass.Compacts: case VehicleClass.Sedans: case VehicleClass.SUVs: case VehicleClass.Coupes:
                case VehicleClass.Muscle: case VehicleClass.SportsClassics: case VehicleClass.Sports: case VehicleClass.Super:
                case VehicleClass.Motorcycles: case VehicleClass.OffRoad: case VehicleClass.Industrial: case VehicleClass.Utility:
                case VehicleClass.Vans: case VehicleClass.Commercial:
                    return true;
                default:
                    return false;
            }
        }

        // =================================================================== placing
        private bool Spawn(Ped me, Vector3 at, int now)
        {
            Model m;
            if (!ChooseModel(now, out m)) return false;
            bool ok = false;
            try
            {
                Entity body = me.IsInVehicle() ? (Entity)me.CurrentVehicle : me;
                Vector3 fwd = body.ForwardVector;
                bool moving = body.Speed > 6f;
                for (int attempt = 0; attempt < 3 && !ok; attempt++)
                {
                    // Moving: ahead, where you will meet the traffic. Stopped: all around.
                    float dx, dy;
                    if (moving) TrafficRules.Rotate(fwd.X, fwd.Y, (float)(rng.NextDouble() * 150.0 - 75.0), out dx, out dy);
                    else TrafficRules.Rotate(0f, 1f, (float)(rng.NextDouble() * 360.0), out dx, out dy);
                    float lo = moving ? minVisible : minHidden;
                    float dist = lo + (float)rng.NextDouble() * (maxDist - lo);
                    Vector3 pos; float heading; int lanes;
                    if (!Node(new Vector3(at.X + dx * dist, at.Y + dy * dist, at.Z), rng.Next(0, 4), out pos, out heading, out lanes)) continue;
                    bool visible = Function.Call<bool>(Hash.IS_SPHERE_VISIBLE, pos.X, pos.Y, pos.Z, 3f);
                    if (!TrafficRules.SpawnDistanceOk(pos.DistanceTo(at), visible, minHidden, minVisible, maxDist)) continue;
                    if (lanes >= 2)
                    {
                        // Node sits on the centre line: move to the right-hand lane of its direction.
                        float rx, ry;
                        TrafficRules.RightOf(heading, out rx, out ry);
                        Vector3 lane = new Vector3(pos.X + rx * 2.6f, pos.Y + ry * 2.6f, pos.Z);
                        if (Function.Call<bool>(Hash.IS_POINT_ON_ROAD, lane.X, lane.Y, lane.Z, 0)) pos = lane;
                    }
                    if (World.GetNearbyVehicles(pos, 14f).Length > 0 || World.GetNearbyPeds(pos, 4f).Length > 0) continue;
                    ok = Place(m, pos, heading, visible, now);
                }
            }
            finally { m.MarkAsNoLongerNeeded(); }
            if (ok) { int n; uses[m.Hash] = (uses.TryGetValue(m.Hash, out n) ? n : 0) + 1; }
            return ok;
        }

        // Vans and trucks stream in over a few ticks; ambient copies are already in memory.
        private bool ChooseModel(int now, out Model m)
        {
            m = default(Model);
            if (loadingHash != 0)
            {
                Model l = new Model(loadingHash);
                if (l.IsLoaded) { m = l; loadingHash = 0; return true; }
                if (now - loadingSince < 6000) return false;
                Log("MODEL_TIMEOUT " + loadingHash);
                l.MarkAsNoLongerNeeded();
                loadingHash = 0;
                return false;
            }
            int hash;
            Pick k = TrafficRules.ChooseKind(hour, weekend, road, rng.NextDouble());
            if (k != Pick.Ambient)
            {
                string[] list = k == Pick.Van ? Vans : Trucks;
                hash = new Model(list[rng.Next(list.Length)]).Hash;
            }
            else if (models.Count > 0)
            {
                List<int> u = new List<int>(models.Count);
                foreach (int h in models) { int n; u.Add(uses.TryGetValue(h, out n) ? n : 0); }
                hash = models[TrafficRules.PickWeighted(u, rng.NextDouble())];
            }
            else hash = new Model(Sedans[rng.Next(Sedans.Length)]).Hash;   // empty road: plain sedans
            Model c = new Model(hash);
            if (!c.IsInCdImage || !c.IsVehicle) return false;
            c.Request();
            if (c.IsLoaded) { m = c; return true; }
            loadingHash = hash;
            loadingSince = now;
            return false;
        }

        private static bool Node(Vector3 near, int nth, out Vector3 pos, out float heading, out int lanes)
        {
            OutputArgument p = new OutputArgument(), h = new OutputArgument(), l = new OutputArgument();
            try
            {
                bool ok = Function.Call<bool>(Hash.GET_NTH_CLOSEST_VEHICLE_NODE_WITH_HEADING, near.X, near.Y, near.Z, nth, p, h, l, 0, 3f, 0f);
                pos = ok ? p.GetResult<Vector3>() : Vector3.Zero;
                heading = ok ? h.GetResult<float>() : 0f;
                lanes = ok ? l.GetResult<int>() : 0;
                return ok && pos != Vector3.Zero;
            }
            finally { p.Dispose(); h.Dispose(); l.Dispose(); }
        }

        private bool Place(Model m, Vector3 pos, float heading, bool visible, int now)
        {
            Vehicle v = Vehicle.Create(m, pos, heading);
            if (v == null || !v.Exists()) return false;
            if (visible) v.Opacity = 0;   // in your field of view: fades in instead of popping
            v.PlaceOnGround();
            Ped drv = v.CreateRandomPedOnSeat(VehicleSeat.Driver);
            if (drv == null || !drv.Exists()) { v.Delete(); return false; }
            if (passengers && v.PassengerCapacity >= 1 && rng.NextDouble() < TrafficRules.PassengerChance(hour, weekend))
                v.CreateRandomPedOnSeat(VehicleSeat.Passenger);
            v.DirtLevel = TrafficRules.Dirt(area, rain, rng.NextDouble());
            v.IsEngineRunning = true;
            float speed = TrafficRules.StartSpeedMs(TrafficRules.Classify(World.GetStreetName(pos)), TrafficRules.Rush(hour, weekend), rain, rng.NextDouble());
            Function.Call(Hash.SET_DRIVER_ABILITY, drv.Handle, .55f + .45f * (float)rng.NextDouble());
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, drv.Handle, .5f * (float)rng.NextDouble());
            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, drv.Handle, v.Handle, speed, NormalDriving);
            v.ForwardSpeed = speed;   // already rolling: the cars behind never meet a stopped car
            placed.Add(new Placed { Car = v, Born = now, FadeFrom = visible ? now : -1 });
            return true;
        }

        // =================================================================== lifecycle
        private void Fade()
        {
            int now = Game.GameTime;
            foreach (Placed p in placed)
            {
                if (p.FadeFrom < 0) continue;
                if (p.Car == null || !p.Car.Exists()) { p.FadeFrom = -1; continue; }
                int a = (now - p.FadeFrom) * 255 / 1500;
                if (a >= 255) { p.Car.ResetOpacity(); p.FadeFrom = -1; }
                else p.Car.Opacity = Math.Max(0, a);
            }
        }

        private void Manage(Ped me, Vector3 at, int now)
        {
            for (int i = placed.Count - 1; i >= 0; i--)
            {
                Vehicle v = placed[i].Car;
                if (v == null || !v.Exists()) { placed.RemoveAt(i); continue; }
                Ped drv = v.Driver;
                // Crashed, driver gone or you took it: it is a normal car now, never deleted under you.
                bool broken = v.IsDead || drv == null || !drv.Exists() || drv.IsDead || drv.IsPlayer || me.IsInVehicle(v);
                Fate f = broken ? Fate.Release : TrafficRules.Decide(v.Position.DistanceTo(at), v.IsOnScreen, now - placed[i].Born, releaseDist, removeDist, maxAgeMs);
                if (f == Fate.Keep) continue;
                if (f == Fate.Release) { Release(v); statRelease++; }
                else { Remove(v); statRemove++; }
                placed.RemoveAt(i);
            }
        }

        // Hands the car and its occupants to the game population: other mods now see ordinary traffic.
        private static void Release(Vehicle v)
        {
            if (!v.Exists()) return;
            v.ResetOpacity();
            foreach (Ped p in v.Occupants) if (p != null && p.Exists() && !p.IsPlayer) p.MarkAsNoLongerNeeded();
            v.MarkAsNoLongerNeeded();
        }

        private static void Remove(Vehicle v)
        {
            foreach (Ped p in v.Occupants) if (p != null && p.Exists() && !p.IsPlayer) p.Delete();
            v.Delete();
        }

        private void ReleaseAll()
        {
            foreach (Placed p in placed) if (p.Car != null && p.Car.Exists()) Release(p.Car);
            placed.Clear();
            if (loadingHash != 0) { new Model(loadingHash).MarkAsNoLongerNeeded(); loadingHash = 0; }
        }

        // =================================================================== log
        private string Status()
        {
            return "zone=" + area + " road=" + road + " wanted=" + wanted + " counted=" + counted + " pending=" + placed.Count +
                " fps=" + fps.ToString("F0", Inv) + " placed=" + statSpawn + " released=" + statRelease + " removed=" + statRemove +
                (paused.Length > 0 ? " pause=" + paused : "");
        }

        private static void Log(string msg)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + " " + msg + Environment.NewLine); }
            catch { }
        }
    }
}
