using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Celeste;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StressTest;

internal static class StressSpawner {
    private static readonly Color[] Palette = {
        Color.Red, Color.Orange, Color.Yellow, Color.Lime, Color.Cyan, Color.DodgerBlue, Color.MediumPurple, Color.HotPink,
    };

    internal static void OnLevelBegin(Level level) {
        bool auto = StressEnv.Enabled || (StressTestModule.Settings?.AutoSpawnOnLevelBegin ?? false);
        if (auto) Spawn(level);
    }

    internal static int CountIn(Level level) {
        if (level == null) return 0;
        int count = 0;
        foreach (Entity entity in level.Entities) {
            if (entity is StressEntity) count++;
        }
        return count;
    }

    internal static int ComponentsIn(Level level) {
        if (level == null) return 0;
        int count = 0;
        foreach (Entity entity in level.Entities) {
            if (entity is StressEntity) count += entity.Components.Count;
        }
        return count;
    }

    internal static void Spawn(Level level) {
        if (level == null) return;
        Clear(level);

        int count = StressConfig.Count;
        if (count <= 0) {
            StressLog.Info("entity count is 0, nothing spawned");
            return;
        }

        int parts = StressConfig.Parts;
        int work = StressConfig.Work;
        int payload = StressConfig.Payload;

        Stopwatch spawnWatch = Stopwatch.StartNew();
        Rectangle bounds = level.Bounds;
        Vector2 center = level.Camera.Position + new Vector2(160f, 90f);
        int cols = (int) Math.Ceiling(Math.Sqrt(count));
        int rows = (int) Math.Ceiling(count / (double) cols);
        const float spacing = 14f;

        for (int i = 0; i < count; i++) {
            int col = i % cols;
            int row = i / cols;
            Vector2 position = center + new Vector2(
                (col - (cols - 1) / 2f) * spacing,
                (row - (rows - 1) / 2f) * spacing);
            position.X = MathHelper.Clamp(position.X, bounds.Left + 8f, bounds.Right - 8f);
            position.Y = MathHelper.Clamp(position.Y, bounds.Top + 8f, bounds.Bottom - 8f);
            level.Add(new StressEntity(position, parts, work, payload, Palette[i % Palette.Length]));
        }

        spawnWatch.Stop();
        StressStats.Reset();
        StressStats.SpawnMs = spawnWatch.Elapsed.TotalMilliseconds;
        EnsureHud(level);
        StressLog.Info(string.Format(
            "spawned {0} entities ({1} work components, work={2}, payload={3} floats) in {4:F2}ms - {5} / {6}",
            count, count * parts, work, payload, StressStats.SpawnMs, level.Session.Area.GetSID(), level.Session.Level));
    }

    internal static void Clear(Level level) {
        if (level == null) return;
        List<Entity> doomed = new();
        foreach (Entity entity in level.Entities) {
            if (entity is StressEntity) doomed.Add(entity);
        }
        foreach (Entity entity in doomed) {
            level.Remove(entity);
        }
    }

    internal static void EnsureHud(Level level) {
        foreach (Entity entity in level.Entities) {
            if (entity is StressHud) return;
        }
        level.Add(new StressHud());
    }

    internal static string Report(Level level, string tag) {
        int entities = CountIn(level);
        int components = ComponentsIn(level);
        string line = string.Format(
            "report[{0}] entities={1} components={2} stressMs={3:F2} levelMs={4:F2} frameMs={5:F2} heapMB={6:F1}",
            tag, entities, components, StressStats.StressMs, StressStats.LevelMs, StressStats.FrameMs,
            StressStats.HeapBytes / 1048576.0);
        return line;
    }

    internal static void WriteRecord(string kind, Dictionary<string, object> extra) {
        try {
            Dictionary<string, object> record = new() {
                ["time"] = DateTime.Now.ToString("o"),
                ["kind"] = kind,
                ["mods"] = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(Everest.Modules, m => m.Metadata?.Name + "@" + m.Metadata?.VersionString)),
            };
            if (extra != null) {
                foreach (KeyValuePair<string, object> pair in extra) record[pair.Key] = pair.Value;
            }
            string line = JsonSerializer.Serialize(record);
            File.AppendAllText(StressEnv.Out, line + "\n");
            StressLog.Info("RESULT " + line);
        } catch (Exception e) {
            StressLog.Info("write record failed: " + e);
        }
    }
}

/// <summary>Small on-screen readout of what the stress test is doing right now.</summary>
public class StressHud : Entity {
    private int frames;

    public StressHud() : base(Vector2.Zero) {
        Depth = 100000;
    }

    public override void Render() {
        base.Render();
        if (!StressConfig.Hud) return;
        Level level = Scene as Level;
        if (level == null) return;

        int entities = StressSpawner.CountIn(level);
        if (entities <= 0) return;

        frames++;
        Vector2 position = level.Camera.Position + new Vector2(8f, 8f);
        Vector2 scale = Vector2.One * 0.35f;
        Color color = Color.White;
        ActiveFont.Draw($"STRESS  {entities} entities / {StressSpawner.ComponentsIn(level)} components  (spawn {StressStats.SpawnMs:F1}ms)", position, Vector2.Zero, scale, color);
        ActiveFont.Draw($"update {StressStats.StressMedian:F2}ms median ({StressStats.StressMs:F2} avg)   level {StressStats.LevelMedian:F2}ms   frame {StressStats.FrameMs:F2}ms   heap {StressStats.HeapBytes / 1048576.0:F0}MB", position + new Vector2(0f, 14f), Vector2.Zero, scale, color);
        ActiveFont.Draw("F7 toggle  F8 count x2  F9 respawn + report", position + new Vector2(0f, 28f), Vector2.Zero, scale * 0.8f, Color.LightGray);
    }
}
