using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using Celeste;
using Celeste.Mod;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.StressTest;

internal static class StressLog {
    internal static void Info(string message) {
        Console.WriteLine("[StressTest] " + message);
    }
}

internal static class Timing {
    internal static int Frame;
}

/// <summary>
/// Env-driven configuration. Only used for automated runs (STRESS=1); in normal play the
/// Everest settings menu is the source of truth.
/// </summary>
internal static class StressEnv {
    internal static bool Enabled;
    internal static int Count = 400;
    internal static int Parts = 3;
    internal static int Work = 30;
    internal static int Payload = 256;
    internal static bool Markers = true;
    internal static bool Hud = true;
    internal static int Frames = 600;
    internal static int Warmup = 120;
    internal static int AreaId = 1;
    internal static string Sid;
    internal static string Out = Path.Combine(Path.GetTempPath(), "stress-test.jsonl");
    internal static bool ExitAfter;
    internal static bool AutoStart;

    private static bool loaded;

    internal static void Load() {
        if (loaded) return;
        loaded = true;
        Enabled = Environment.GetEnvironmentVariable("STRESS") == "1";
        if (!Enabled) return;
        Out = Get("STRESS_OUT") ?? Out;
        Sid = Get("STRESS_SID");
        AutoStart = Get("STRESS_AUTO") == "1";
        ExitAfter = Get("STRESS_EXIT") == "1";
        Count = Math.Max(0, GetInt("STRESS_COUNT", Count));
        Parts = Math.Max(1, GetInt("STRESS_PARTS", Parts));
        Work = Math.Max(0, GetInt("STRESS_WORK", Work));
        Payload = Math.Max(0, GetInt("STRESS_PAYLOAD", Payload));
        Frames = Math.Max(1, GetInt("STRESS_FRAMES", Frames));
        Warmup = Math.Max(0, GetInt("STRESS_WARMUP", Warmup));
        AreaId = GetInt("STRESS_AREA", AreaId);
        Markers = GetInt("STRESS_MARKERS", 1) != 0;
        Hud = GetInt("STRESS_HUD", 1) != 0;
        StressLog.Info($"env: count={Count} parts={Parts} work={Work} payload={Payload} frames={Frames} warmup={Warmup} area={AreaId} sid={Sid} auto={AutoStart} out={Out}");
    }

    private static string Get(string name) {
        string value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int GetInt(string name, int fallback) {
        string raw = Get(name);
        return int.TryParse(raw, out int value) ? value : fallback;
    }
}

/// <summary>Effective configuration: env wins during automated runs, settings otherwise.</summary>
internal static class StressConfig {
    private static StressTestSettings Settings => StressTestModule.Settings;

    internal static int Count => Clamp(StressEnv.Enabled ? StressEnv.Count : Settings?.EntityCount ?? 400, 0, 20000);
    internal static int Parts => Clamp(StressEnv.Enabled ? StressEnv.Parts : Settings?.PartsPerEntity ?? 3, 1, 64);
    internal static int Work => Clamp(StressEnv.Enabled ? StressEnv.Work : Settings?.WorkPerPart ?? 30, 0, 2000);
    internal static int Payload => Clamp(StressEnv.Enabled ? StressEnv.Payload : Settings?.PayloadFloats ?? 256, 0, 65536);
    internal static bool Markers => StressEnv.Enabled ? StressEnv.Markers : Settings?.DrawMarkers ?? true;
    internal static bool Hud => StressEnv.Enabled ? StressEnv.Hud : Settings?.ShowHud ?? true;

    private static int Clamp(int value, int min, int max) {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}

public class StressTestSettings : EverestModuleSettings {
    [SettingRange(min: 0, max: 4000)]
    public int EntityCount { get; set; } = 400;

    [SettingRange(min: 1, max: 16)]
    public int PartsPerEntity { get; set; } = 3;

    [SettingRange(min: 0, max: 400)]
    public int WorkPerPart { get; set; } = 30;

    [SettingRange(min: 0, max: 4096)]
    public int PayloadFloats { get; set; } = 256;

    public bool DrawMarkers { get; set; } = true;

    public bool ShowHud { get; set; } = true;

    public bool AutoSpawnOnLevelBegin { get; set; }
}

/// <summary>Costs shown on the HUD and reported once per second.</summary>
internal static class StressStats {
    internal static double StressMs;      // smoothed sum of our component updates per frame
    internal static double LevelMs;       // smoothed whole Level.Update per frame
    internal static double FrameMs;       // smoothed engine frame time
    internal static double StressMedian;  // median over the last second
    internal static double LevelMedian;   // median over the last second
    internal static double SpawnMs;       // how long the last spawn took
    internal static long HeapBytes;

    private static double rawLevelMs;
    private static long pendingTicks;
    private static long windowStart;
    private static int heapCountdown;
    private static readonly List<double> stressWindow = new();
    private static readonly List<double> levelWindow = new();

    internal static void AddTicks(long ticks) {
        pendingTicks += ticks;
    }

    internal static void OnLevelUpdate(double ms) {
        rawLevelMs = ms;
        LevelMs = LevelMs <= 0 ? ms : LevelMs * 0.9 + ms * 0.1;
    }

    internal static void OnFrame(double frameTimeMs) {
        FrameMs = FrameMs <= 0 ? frameTimeMs : FrameMs * 0.9 + frameTimeMs * 0.1;

        double stress = pendingTicks * 1000.0 / Stopwatch.Frequency;
        pendingTicks = 0;
        StressMs = StressMs <= 0 ? stress : StressMs * 0.9 + stress * 0.1;

        stressWindow.Add(stress);
        levelWindow.Add(rawLevelMs);

        long now = Stopwatch.GetTimestamp();
        if (windowStart == 0) windowStart = now;
        if (now - windowStart >= Stopwatch.Frequency) {
            StressMedian = Median(stressWindow);
            LevelMedian = Median(levelWindow);
            stressWindow.Clear();
            levelWindow.Clear();
            windowStart = now;
            StressLog.Info(string.Format(
                "stats: stress update median={0:F2}ms avg={1:F2}ms | level.update median={2:F2}ms | frame={3:F2}ms | heap={4:F0}MB",
                StressMedian, StressMs, LevelMedian, FrameMs, HeapBytes / 1048576.0));
        }

        if (--heapCountdown <= 0) {
            heapCountdown = 30;
            HeapBytes = GC.GetTotalMemory(false);
        }
    }

    private static double Median(List<double> values) {
        if (values.Count == 0) return 0;
        double[] sorted = values.ToArray();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    internal static void Reset() {
        StressMs = 0;
        LevelMs = 0;
        FrameMs = 0;
        StressMedian = 0;
        LevelMedian = 0;
        PendingTicksReset();
        heapCountdown = 0;
    }

    private static void PendingTicksReset() {
        pendingTicks = 0;
        rawLevelMs = 0;
        windowStart = 0;
        stressWindow.Clear();
        levelWindow.Clear();
    }
}

public class StressTestModule : EverestModule {
    public static StressTestModule Instance { get; private set; }

    public override Type SettingsType => typeof(StressTestSettings);
    public static StressTestSettings Settings => (StressTestSettings) Instance?._Settings;

    private const Keys ToggleKey = Keys.F7;
    private const Keys DensityKey = Keys.F8;
    private const Keys ReportKey = Keys.F9;

    public StressTestModule() {
        Instance = this;
    }

    public override void Load() {
        On.Monocle.Engine.Update += OnEngineUpdate;
        On.Celeste.Level.Begin += OnLevelBegin;
        On.Celeste.Level.Update += OnLevelUpdate;
        On.Celeste.OuiMainMenu.ctor += OnMainMenuCtor;
        StressEnv.Load();
        StressLog.Info("module loaded");
    }

    public override void Unload() {
        On.Monocle.Engine.Update -= OnEngineUpdate;
        On.Celeste.Level.Begin -= OnLevelBegin;
        On.Celeste.Level.Update -= OnLevelUpdate;
        On.Celeste.OuiMainMenu.ctor -= OnMainMenuCtor;
        StressLog.Info("module unloaded");
    }

    private static void OnMainMenuCtor(On.Celeste.OuiMainMenu.orig_ctor orig, OuiMainMenu self) {
        orig(self);
        if (!StressEnv.Enabled || !StressEnv.AutoStart) return;
        self.Add(new StressAutoStarter());
    }

    private static void OnLevelBegin(On.Celeste.Level.orig_Begin orig, Level self) {
        orig(self);
        StressStats.Reset();
        StressSpawner.OnLevelBegin(self);
        if (StressEnv.Enabled) StressDriver.OnLevelBegin(self);
    }

    private static void OnLevelUpdate(On.Celeste.Level.orig_Update orig, Level self) {
        long start = Stopwatch.GetTimestamp();
        orig(self);
        StressStats.OnLevelUpdate((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
    }

    private static void OnEngineUpdate(On.Monocle.Engine.orig_Update orig, Engine self, GameTime gameTime) {
        long start = Stopwatch.GetTimestamp();
        orig(self, gameTime);
        Timing.Frame++;
        StressStats.OnFrame((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);

        HandleHotkeys();
        if (StressEnv.Enabled) StressDriver.Tick();
    }

    private static void HandleHotkeys() {
        if (MInput.Keyboard == null) return;
        Level level = Engine.Scene as Level;

        if (MInput.Keyboard.Pressed(ToggleKey)) {
            if (level == null) {
                StressLog.Info("no level loaded, nothing to toggle");
            } else if (StressSpawner.CountIn(level) > 0) {
                StressSpawner.Clear(level);
                StressLog.Info("stress entities cleared");
            } else {
                StressSpawner.Spawn(level);
            }
        }

        if (MInput.Keyboard.Pressed(DensityKey) && level != null && StressTestModule.Settings != null) {
            int next = StressTestModule.Settings.EntityCount <= 0 ? 100 : StressTestModule.Settings.EntityCount * 2;
            if (next > 3200) next = 100;
            StressTestModule.Settings.EntityCount = next;
            if (StressSpawner.CountIn(level) > 0) StressSpawner.Spawn(level);
            StressLog.Info($"entity count -> {next}");
        }

        if (MInput.Keyboard.Pressed(ReportKey) && level != null) {
            StressSpawner.Spawn(level);
            StressLog.Info(StressSpawner.Report(level, "hotkey"));
        }
    }
}
