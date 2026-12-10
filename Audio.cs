using FMODUnity;
using System.Runtime.InteropServices;
using System.Text;
using FMODCustom;
using SonsSdk;

namespace Cryptids;

// His voice and body come from the game's own sound banks (creature barks, stomps, creeping whooshes, thunder),
// detuned lower and varied on every play. Only the radio static is made here, sample by sample.
public static class Audio
{
    const int Rate = 22050;

    public class Loop
    {
        public Sound S;
        // A looping game event instead of a made wave, when set.
        public string Ev;
        public float Pitch = 1, Gain = 1;
        Channel _ch;
        FMOD.Studio.EventInstance _e;
        bool _on;
        public float Vol;

        public void Set(float v, float fade)
        {
            Vol = UnityEngine.Mathf.MoveTowards(Vol, v, fade * UnityEngine.Time.unscaledDeltaTime);
            if (Vol > 0.002f)
            {
                if (Ev != null)
                {
                    if (!_on && Studio(out var fm))
                    {
                        _e = fm.GetEvent(Ev);
                        _e.setPitch(Pitch);
                        _e.start();
                        _on = true;
                    }
                    if (_on && _e.isValid())
                    {
                        _e.set3DAttributes(RuntimeUtils.To3DAttributes(Ear()));
                        _e.setVolume(Vol * Gain);
                        _e.setPaused(_paused);
                    }
                    return;
                }
                if (!_on || !Playing()) { _ch = Start(S, Vol, false); _on = true; }
                _ch.setVolume(Vol * SoundTools.SfxVolume);
            }
            else if (_on) Stop();
        }

        bool Playing() => _ch.isPlaying(out var p) == RESULT.OK && p;

        public void Stop()
        {
            if (_on)
            {
                if (Ev != null) { if (_e.isValid()) { _e.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT); _e.release(); } }
                else _ch.stop();
            }
            _on = false;
            Vol = 0;
        }
    }

    // A point in his direction, close enough that our own volume, not the event's distance falloff, decides loudness.
    public static UnityEngine.Vector3? Toward(Slender s)
    {
        if (s == null || !s.A) return null;
        var ear = Ear();
        var d = s.Pos + UnityEngine.Vector3.up * 2 - ear;
        return ear + d.normalized * UnityEngine.Mathf.Min(d.magnitude, 6f);
    }

    static bool Studio(out FMOD_StudioSystem fm) => FMOD_StudioSystem.TryGetInstance(out fm, false) && fm;

    static UnityEngine.Vector3 Ear() => TheForest.Utils.LocalPlayer.MainCamTr ? TheForest.Utils.LocalPlayer.MainCamTr.position : UnityEngine.Vector3.zero;

    // Game one-shots still playing, so pausing can hold them too.
    static readonly List<FMOD.Studio.EventInstance> _live = new();
    static readonly HashSet<string> _logged = new();

    // The snapshot the game uses to fade the forest ambience out: on during his silences.
    static FMOD.Studio.EventInstance _ambOff;
    static bool _ambOn;
    public static void Silence(bool on)
    {
        if (on == _ambOn || !Studio(out var fm)) return;
        _ambOn = on;
        if (on) { _ambOff = fm.GetEvent("snapshot:/amb_off"); _ambOff.start(); }
        else if (_ambOff.isValid()) { _ambOff.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT); _ambOff.release(); }
    }

    public static Loop Static, Drone, Hunt;
    // Each one-shot has a few takes; every play picks one and detunes it a little lower, so it never repeats exactly.
    public class Bank
    {
        public Sound[] Takes;
        public string[] Events;
        public float Lo = 0.78f, Hi = 0.95f, Gain = 1;
    }

    public static Bank Sting, Scream, Thump, Thunder, Horror, Tilt, Pain;
    static bool _ready;

    public static void Init()
    {
        if (_ready) return;
        _ready = true;
        var w = Prepare().Result;
        Static = new Loop { S = Make(w[0], true) };
        // Distant groans under everything when he is near; a hollow wind while he hunts.
        Drone = new Loop { S = Make(w[1], true), Ev = "event:/ambient/caves/cave_distant_groans", Pitch = 0.7f, Gain = 1.4f };
        Hunt = new Loop { S = Make(w[2], true), Ev = "event:/ambient/caves/cave_wind_loop", Pitch = 0.8f, Gain = 1.2f };
        // Him moving: a creeping rush of air, never the same twice.
        Sting = new Bank
        {
            Takes = new[] { Make(w[3], false), Make(w[4], false), Make(w[5], false) },
            Events = new[] { "event:/mutants/foley/CreepyFoley/whooshes_creeps_fast", "event:/endgame/sfx_endgame/end_boss/whooshes_creeps", "event:/mutants/foley/CreepyFoley/whooshes_creeps_quiet" },
            Lo = 0.62f, Hi = 0.8f, Gain = 1.3f,
        };
        // His voice: the end boss's barks and rears, dragged down.
        Scream = new Bank
        {
            Takes = new[] { Make(w[6], false), Make(w[7], false), Make(w[8], false) },
            Events = new[] { "event:/endgame/sfx_endgame/end_boss/boss_barks", "event:/endgame/sfx_endgame/end_boss/boss_attack_rear", "event:/mutants/creepies/armsy/armsy_vox_grunt_aggressive" },
            Lo = 0.55f, Hi = 0.72f, Gain = 1.2f,
        };
        Thump = new Bank
        {
            Takes = new[] { Make(w[9], false), Make(w[10], false) },
            Events = new[] { "event:/mutants/creepies/cowman/cowman_stomp_big", "event:/endgame/sfx_endgame/end_boss/boss_foot_large", "event:/mutants/creepies/Worm/worm_fleshpile_impact" },
            Lo = 0.7f, Hi = 0.9f,
        };
        Thunder = new Bank { Takes = new[] { Make(w[11], false), Make(w[12], false) }, Events = new[] { "event:/ambient/rain/thunder" }, Lo = 0.85f, Hi = 1f, Gain = 1.5f };
        // The big moments: the game's own horror stings.
        Horror = new Bank { Takes = Sting.Takes, Events = new[] { "event:/music/horror_sting", "event:/music/ambush" }, Lo = 0.85f, Hi = 0.95f };
        // The Bigfoot hurt: a short deep grunt.
        Pain = new Bank { Takes = Scream.Takes, Events = new[] { "event:/mutants/creepies/armsy/armsy_vox_grunt_aggressive" }, Lo = 0.42f, Hi = 0.55f, Gain = 1.1f };
        // His head cocking before the stare.
        Tilt = new Bank { Takes = Thump.Takes, Events = new[] { "event:/endgame/sfx_endgame/timmy_artifact/timmy_neck_tilt" }, Lo = 0.6f, Hi = 0.75f, Gain = 1.5f };
    }

    public static void StopAll()
    {
        Static?.Stop();
        Drone?.Stop();
        Hunt?.Stop();
        Silence(false);
    }

    public static void Play(Bank b, float vol) => Play(b, vol, null);

    public static void Play(Bank b, float vol, UnityEngine.Vector3? at)
    {
        if (!_ready || b == null || vol <= 0.01f) return;
        if (b.Events != null && Studio(out var fm))
        {
            var path = b.Events[UnityEngine.Random.Range(0, b.Events.Length)];
            var e = fm.PlayOneShot(path, at ?? Ear(), null);
            if (!e.isValid() && _logged.Add(path)) RedLoader.RLog.Msg($"[Cryptids] missing sound {path}");
            if (e.isValid())
            {
                e.setVolume(UnityEngine.Mathf.Min(2f, vol * b.Gain));
                e.setPitch(UnityEngine.Random.Range(b.Lo, b.Hi));
                if (_paused) e.setPaused(true);
                _live.RemoveAll(x => !x.isValid());
                _live.Add(e);
                return;
            }
        }
        var ch = Start(b.Takes[UnityEngine.Random.Range(0, b.Takes.Length)], vol, true);
        ch.setPitch(UnityEngine.Random.Range(b.Lo, b.Hi));
        ch.setPaused(_paused);
    }

    // All his sounds share one group, so pausing the game pauses them together.
    static ChannelGroup _group;
    static bool _hasGroup, _paused;

    public static void Pause(bool on)
    {
        if (on == _paused) return;
        _paused = on;
        if (_hasGroup) _group.setPaused(on);
        _live.RemoveAll(x => !x.isValid());
        foreach (var e in _live) e.setPaused(on);
    }

    static Channel Start(Sound s, float vol, bool paused)
    {
        var sys = SoundTools.CoreSystem.Value;
        if (!_hasGroup)
        {
            sys.getMasterChannelGroup(out var master);
            sys.createChannelGroup("Cryptids", out _group);
            master.addGroup(_group, true, out _);
            _hasGroup = true;
        }
        var group = _group;
        sys.playSound(s, group, true, out var ch);
        ch.setVolume(vol * SoundTools.SfxVolume);
        ch.setPaused(paused);
        return ch;
    }

    static System.Threading.Tasks.Task<byte[][]> _waves;

    // The sounds are pure arithmetic, so they are synthesised on a worker thread while the title screen is up
    // (same order, same seed, same sounds as before); entering the world only hands the finished bytes to FMOD.
    public static System.Threading.Tasks.Task<byte[][]> Prepare() => _waves ??= System.Threading.Tasks.Task.Run(() => new[]
    {
        Wav(StaticWave()), Wav(DroneWave()), Wav(HuntWave()),
        Wav(StingWave(1f, 0)), Wav(StingWave(0.8f, 1)), Wav(StingWave(0.67f, 2)),
        Wav(ScreamWave(0.7f)), Wav(ScreamWave(0.58f)), Wav(ScreamWave(0.5f)),
        Wav(ThumpWave(1f)), Wav(ThumpWave(0.8f)),
        Wav(ThunderWave()), Wav(ThunderWave()),
    });

    static Sound Make(byte[] bytes, bool loop)
    {
        var info = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), length = (uint)bytes.Length };
        var mode = MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE._2D | (loop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
        SoundTools.CoreSystem.Value.createSound(bytes, mode, ref info, out var s);
        return s;
    }

    static byte[] Wav(float[] s)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + s.Length * 2);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(s.Length * 2);
        foreach (var x in s) w.Write((short)(Math.Clamp(x, -1f, 1f) * 32767));
        return ms.ToArray();
    }

    static readonly System.Random R = new(7);
    static float N() => (float)(R.NextDouble() * 2 - 1);
    const float Tau = MathF.PI * 2;

    // Broken-radio static: bright noise that flutters and drops out, with crackles.
    static float[] StaticWave()
    {
        var n = Rate * 3;
        var s = new float[n];
        float lp = 0, hp = 0, gate = 1, crack = 0;
        for (var i = 0; i < n; i++)
        {
            var x = N();
            lp += (x - lp) * 0.3f;
            hp = lp * 1.2f;
            if (i % 441 == 0) gate = R.NextDouble() < 0.12 ? 0.25f : 0.7f + (float)R.NextDouble() * 0.3f;
            if (R.NextDouble() < 0.0006) crack = 1;
            crack *= 0.993f;
            var t = (float)i / Rate;
            var flutter = 0.75f + 0.25f * MathF.Sin(Tau * 9 * t) * MathF.Sin(Tau * 1.0f / 3 * t);
            s[i] = (hp * 0.5f * gate * flutter + N() * crack * 0.8f) * 0.8f;
        }
        Fade(s, 0.01f);
        return s;
    }

    // A slow, low drone that beats against itself. Frequencies are whole cycles over the 8 s loop.
    static float[] DroneWave()
    {
        var n = Rate * 8;
        var s = new float[n];
        float lp = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            var am = 0.7f + 0.3f * MathF.Sin(Tau * 0.25f * t);
            var x = MathF.Sin(Tau * 41.25f * t) * 0.45f + MathF.Sin(Tau * 55f * t) * 0.3f + MathF.Sin(Tau * 61.75f * t) * 0.25f * (0.5f + 0.5f * MathF.Sin(Tau * 0.125f * t));
            x += MathF.Sin(Tau * 880.125f * t + MathF.Sin(Tau * 0.5f * t) * 3) * 0.025f;
            lp += (N() - lp) * 0.02f;
            s[i] = (x * am + lp * 0.9f) * 0.55f;
        }
        return s;
    }

    // Hunt music: a heartbeat at 80 bpm over a pulsing low saw and bursts of static. 6 s, 8 beats.
    static float[] HuntWave()
    {
        var n = Rate * 6;
        var s = new float[n];
        float lp = 0, nlp = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            var beat = t % 0.75f;
            var thump = Beat(beat) + Beat(beat - 0.18f) * 0.7f;
            var saw = (t * 55f % 1f) * 2 - 1 + ((t * 55.5f) % 1f) * 2 - 1;
            var env = 0.35f + 0.65f * MathF.Pow(1 - beat / 0.75f, 2);
            lp += (saw - lp) * (0.02f + 0.05f * env);
            var bar = t % 1.5f;
            nlp += (N() - nlp) * 0.5f;
            var burst = bar > 1.3f ? nlp * 0.25f * (1.5f - bar) * 5 : 0;
            s[i] = thump * 0.9f + lp * 0.22f * env + burst;
        }
        return s;
    }

    static float Beat(float t) => t < 0 || t > 0.16f ? 0 : MathF.Sin(Tau * (52 - t * 120) * t) * MathF.Exp(-t * 28) * 1.1f;

    // A hard hit of noise and a clashing chord that falls away.
    static float[] StingWave(float pitch, int chord)
    {
        var n = (int)(Rate * 1.8f);
        var s = new float[n];
        var chords = new[]
        {
            new[] { 116.5f, 123.5f, 155.6f, 233.1f, 246.9f },
            new[] { 110f, 116.5f, 164.8f, 220f, 233.1f },
            new[] { 98f, 103.8f, 146.8f, 196f, 207.7f },
        };
        var f = chords[chord].Select(q => q * pitch).ToArray();
        float ph = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            var env = MathF.Exp(-t * 2.6f) * MathF.Min(1, t * 300);
            float x = 0;
            foreach (var q in f) x += (q * t * (1 - t * 0.12f) % 1f * 2 - 1) * 0.18f;
            ph += Tau * (450 * pitch * MathF.Exp(-t * 3) + 45) / Rate;
            x += MathF.Sin(ph) * 0.35f;
            x += N() * MathF.Exp(-t * 6) * 0.9f;
            s[i] = MathF.Tanh(x * 1.6f) * env;
        }
        return s;
    }

    // A wailing, broken scream for phase changes and death.
    static float[] ScreamWave(float low)
    {
        var n = (int)(Rate * 2.8f);
        var s = new float[n];
        float ph = 0, ph2 = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            var k = t / 2.8f;
            var pitch = (300 + 500 * MathF.Sin(MathF.PI * MathF.Min(1, k * 1.6f)) - 220 * k + MathF.Sin(Tau * 11 * t) * 40) * low;
            ph += Tau * pitch / Rate;
            ph2 += Tau * pitch * 1.505f / Rate;
            var env = MathF.Min(1, t * 8) * MathF.Pow(1 - k, 1.5f);
            var x = MathF.Sin(ph) + 0.6f * MathF.Sin(ph2) + 0.4f * MathF.Sin(ph * 3.01f);
            x = MathF.Tanh(x * 2.2f) * 0.55f + N() * 0.5f * (0.6f + 0.4f * MathF.Sin(Tau * 17 * t));
            s[i] = x * env * 0.85f;
        }
        return s;
    }

    // A sharp crack, then a long rolling rumble.
    static float[] ThunderWave()
    {
        var n = (int)(Rate * 4.5f);
        var s = new float[n];
        float lp = 0, lp2 = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            var x = N();
            lp += (x - lp) * 0.05f;
            lp2 += (lp - lp2) * 0.04f;
            var crack = x * MathF.Exp(-t * 18) * 1.2f;
            var roll = lp2 * 6f * MathF.Exp(-t * 0.9f) * (0.7f + 0.3f * MathF.Sin(t * 5.3f) * MathF.Sin(t * 2.1f));
            s[i] = Math.Clamp(crack + roll, -1f, 1f) * 0.95f;
        }
        return s;
    }

    // One deep thud, for a blink.
    static float[] ThumpWave(float pitch)
    {
        var n = (int)(Rate * 0.9f);
        var s = new float[n];
        float lp = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / Rate;
            lp += (N() - lp) * 0.08f;
            s[i] = (MathF.Sin(Tau * (70 - t * 40) * pitch * t) * MathF.Exp(-t * 6) + lp * MathF.Exp(-t * 10) * 1.5f) * 0.9f;
        }
        return s;
    }

    static void Fade(float[] s, float secs)
    {
        var k = (int)(secs * Rate);
        for (var i = 0; i < k && i < s.Length; i++)
        {
            var g = (float)i / k;
            s[i] *= g;
            s[^(i + 1)] *= g;
        }
    }
}
