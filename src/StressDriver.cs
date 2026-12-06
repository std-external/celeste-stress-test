using System;
using System.Collections.Generic;
using Celeste;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StressTest;

/// <summary>
/// Automated run used by the mod's own self-test: start a level, let the stress entities
/// settle, sample for N frames, write one JSON record, optionally exit.
/// Only active when STRESS=1 (plus STRESS_AUTO=1 to start a level from the main menu).
/// </summary>
internal static class StressDriver {
    private static Level level;
    private static int startFrame;
    private static bool finished;
    private static readonly List<double> stressSamples = new();
    private static readonly List<double> levelSamples = new();
    private static readonly List<double> frameSamples = new();

    internal static void OnLevelBegin(Level lv) {
        if (!StressEnv.Enabled) return;
        level = lv;
        startFrame = Timing.Frame;
        finished = false;
        stressSamples.Clear();
        levelSamples.Clear();
        frameSamples.Clear();
        StressLog.Info($"auto: level begin {lv.Session.Area.GetSID()} / {lv.Session.Level} entities={lv.Entities.Count}");
    }

    internal static void Tick() {
        if (!StressEnv.Enabled || finished || level == null) return;
        if (!ReferenceEquals(Engine.Scene, level)) return;

        int elapsed = Timing.Frame - startFrame;
        if (elapsed < StressEnv.Warmup) return;

        stressSamples.Add(StressStats.StressMs);
        levelSamples.Add(StressStats.LevelMs);
        frameSamples.Add(StressStats.FrameMs);

        if (elapsed < StressEnv.Warmup + StressEnv.Frames) return;
        Finish();
    }

    private static void Finish() {
        finished = true;
        if (StressEnv.ExitAfter) {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
        }

        var record = new Dictionary<string, object> {
            ["sid"] = level.Session.Area.GetSID(),
            ["areaId"] = level.Session.Area.ID,
            ["room"] = level.Session.Level,
            ["count"] = StressConfig.Count,
            ["parts"] = StressConfig.Parts,
            ["work"] = StressConfig.Work,
            ["payloadFloats"] = StressConfig.Payload,
            ["entities"] = level.Entities.Count,
            ["stressEntities"] = StressSpawner.CountIn(level),
            ["components"] = StressSpawner.ComponentsIn(level),
            ["stressMs"] = Average(stressSamples),
            ["stressMedian"] = StressStats.StressMedian,
            ["levelMedian"] = StressStats.LevelMedian,
            ["spawnMs"] = StressStats.SpawnMs,
            ["levelMs"] = Average(levelSamples),
            ["frameMs"] = Average(frameSamples),
            ["heapMB"] = GC.GetTotalMemory(true) / 1048576.0,
            ["frames"] = stressSamples.Count,
            ["warmup"] = StressEnv.Warmup,
        };
        StressSpawner.WriteRecord("auto", record);
        StressLog.Info($"auto: done {StressSpawner.Report(level, "auto")}");

        if (StressEnv.ExitAfter) {
            StressLog.Info("exiting");
            Environment.Exit(0);
        }
    }

    private static double Average(List<double> values) {
        if (values.Count == 0) return 0;
        double sum = 0;
        foreach (double value in values) sum += value;
        return sum / values.Count;
    }
}

/// <summary>Starts a level from the main menu so automated runs need no input.</summary>
internal class StressAutoStarter : Component {
    private int frames;

    public StressAutoStarter() : base(true, false) {
    }

    public override void Update() {
        base.Update();
        frames++;
        if (frames < 30) return;
        RemoveSelf();

        AreaKey key = default;
        bool found = false;
        if (!string.IsNullOrEmpty(StressEnv.Sid)) {
            foreach (AreaData data in AreaData.Areas) {
                if (string.Equals(data.SID, StressEnv.Sid, StringComparison.OrdinalIgnoreCase)) {
                    key = new AreaKey(data.ID);
                    found = true;
                    break;
                }
            }
        } else if (StressEnv.AreaId >= 0) {
            key = new AreaKey(StressEnv.AreaId);
            found = true;
        }

        if (!found) {
            StressLog.Info("auto: no area configured");
            return;
        }

        if (SaveData.Instance == null) {
            SaveData.Start(new SaveData(), 0);
            StressLog.Info("auto: created an empty save file");
        }

        // Fill AreaKey.LevelSet on the main thread; the loader thread would otherwise race
        // the non-thread-safe static cache in Everest.
        try {
            foreach (AreaData data in AreaData.Areas) {
                if (!string.IsNullOrEmpty(data.SID)) {
                    AreaKey probe = new AreaKey(data.ID);
                    _ = probe.LevelSet;
                }
            }
        } catch (Exception e) {
            StressLog.Info("auto: levelset prewarm failed: " + e.Message);
        }

        Session session = new Session(key);
        StressLog.Info($"auto: starting level {key.ID}");
        Engine.Scene = new LevelLoader(session, Vector2.One);
    }
}
