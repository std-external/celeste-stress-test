using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StressTest;

/// <summary>
/// A deliberately boring entity: a few components that burn CPU every frame and a payload
/// array that gives save-state deep clones (SRT / muffinHacks) something to copy.
/// </summary>
public class StressEntity : Entity {
    internal readonly float[] Payload;
    internal readonly Color Tint;

    public StressEntity(Vector2 position, int parts, int work, int payloadFloats, Color tint) : base(position) {
        Payload = payloadFloats > 0 ? new float[payloadFloats] : Array.Empty<float>();
        float seed = position.X * 0.013f + position.Y * 0.007f;
        for (int i = 0; i < Payload.Length; i++) {
            Payload[i] = (i % 64) * 0.001f + seed;
        }

        Tint = tint;
        Collider = new Hitbox(4f, 4f);
        Depth = 9000;
        for (int i = 0; i < parts; i++) {
            Add(new StressWork(work, i));
        }
    }

    public override void Render() {
        base.Render();
        if (!StressConfig.Markers) return;
        Draw.Rect(Position.X - 2f, Position.Y - 2f, 4f, 4f, Tint);
    }
}

/// <summary>One component that runs <see cref="work"/> trig iterations per frame.</summary>
public class StressWork : Component {
    private readonly int work;
    private float phase;
    private float accumulator;
    private Vector2 velocity;

    public StressWork(int work, int index) : base(true, false) {
        this.work = work;
        phase = index * 0.37f;
        accumulator = 0.1f + index * 0.01f;
        velocity = new Vector2(index * 0.5f, -index * 0.25f);
    }

    public override void Update() {
        if (work <= 0) return;
        long start = Stopwatch.GetTimestamp();

        float a = accumulator;
        float drift = phase;
        for (int i = 0; i < work; i++) {
            a = a * 0.9997f + (float) Math.Sin(a + i * 0.013f + drift);
        }
        if (float.IsNaN(a) || float.IsInfinity(a) || Math.Abs(a) > 1e6f) {
            a = 0.25f;
        }

        accumulator = a;
        phase = drift + 0.01f;
        velocity = (velocity + new Vector2(a * 0.0001f, -a * 0.00007f)) * 0.999f;

        StressEntity entity = Entity as StressEntity;
        if (entity != null && entity.Payload.Length > 0) {
            int slot = (int) (phase * 100f) % entity.Payload.Length;
            entity.Payload[slot] += a * 0.0001f;
        }

        StressStats.AddTicks(Stopwatch.GetTimestamp() - start);
    }
}
