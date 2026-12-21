using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;

namespace AeroArena3D;

/// <summary>
/// Procedural aviation audio engine: synthesizes realistic multi-layer jet propulsion,
/// afterburner roar, 20mm autocannon bursts, multi-stage explosions, cockpit RWR missile
/// alerts, hit confirmations, mechanical reloads, and hangar ambience into PCM at startup
/// with zero external audio assets.
/// </summary>
internal sealed class GameAudio : IDisposable
{
    public enum MusicTrack
    {
        None = 0,
        Intro = 1,
        Lobby = 2,
        Combat = 3,
        Boss = 4,
        WarpVictory = 5,
        SnowCombat = 6,
        SpaceCombat = 7,
        BossSnow = 8,
        BossSpace = 9
    }

    private const int MusicTrackCount = 10;
    private readonly SoundEffect?[] musicTracks = new SoundEffect?[MusicTrackCount];
    private readonly SoundEffectInstance?[] musicInstances = new SoundEffectInstance?[MusicTrackCount];
    private readonly float[] musicVolumes = new float[MusicTrackCount];
    private const int SampleRate = 44100;
    private const float MasterVolume = 0.85f;

    private SoundEffect? engine;
    private SoundEffect? turbine;
    private SoundEffect? afterburner;
    private SoundEffect? hangarAmbience;
    private SoundEffect? afterburnerIgnite;
    private SoundEffect[] playerShots = Array.Empty<SoundEffect>();
    private SoundEffect[] enemyShots = Array.Empty<SoundEffect>();
    private SoundEffect[] impacts = Array.Empty<SoundEffect>();
    private SoundEffect[] explosions = Array.Empty<SoundEffect>();
    private SoundEffect? missileLaunch;
    private SoundEffect? flare;
    private SoundEffect? hitMarker;
    private SoundEffect? killConfirm;
    private SoundEffect? playerHit;
    private SoundEffect? reloadStart;
    private SoundEffect? reloadComplete;
    private SoundEffect? missileAlert;
    private SoundEffect? ui;
    private SoundEffect? levelUp;
    private SoundEffect? lockTone;
    private SoundEffect? playerDeath;
    private SoundEffect? bossWarning;
    private SoundEffect? introTheme;

    private SoundEffectInstance? engineInstance;
    private SoundEffectInstance? turbineInstance;
    private SoundEffectInstance? afterburnerInstance;
    private SoundEffectInstance? hangarInstance;
    private SoundEffectInstance? introInstance;

    private readonly Random random = new();
    private Vector3 listenerPosition;
    private Vector3 listenerRight = Vector3.UnitX;
    private float missileWarningCooldown;
    private bool disposed;

    public bool Enabled { get; private set; }

    public GameAudio()
    {
        try
        {
            // Seamless multi-layer jet propulsion loops (crossfade-looped broadband noise + harmonics)
            engine = CreateSeamlessNoiseLoop(2.0f, BuildJetExhaustLoop());
            turbine = CreateSeamlessNoiseLoop(2.0f, BuildJetTurbineLoop());
            afterburner = CreateSeamlessNoiseLoop(2.0f, BuildAfterburnerLoop());
            hangarAmbience = CreateSeamlessNoiseLoop(3.0f, BuildHangarAmbienceLoop());

            afterburnerIgnite = CreateTone(0.75f, BuildAfterburnerIgnite());

            playerShots = new[]
            {
                CreateTone(0.19f, BuildAutocannon(1.00f, 0.15f)),
                CreateTone(0.19f, BuildAutocannon(0.95f, 0.62f)),
                CreateTone(0.20f, BuildAutocannon(1.06f, 1.18f)),
                CreateTone(0.18f, BuildAutocannon(0.98f, 1.74f))
            };

            enemyShots = new[]
            {
                CreateTone(0.24f, BuildEnemyCannon(420f, 0.35f)),
                CreateTone(0.26f, BuildEnemyCannon(375f, 0.85f)),
                CreateTone(0.25f, BuildEnemyCannon(455f, 1.42f))
            };

            impacts = new[]
            {
                CreateTone(0.16f, BuildImpact(1650f, 0.2f)),
                CreateTone(0.18f, BuildImpact(1380f, 0.8f)),
                CreateTone(0.20f, BuildImpact(1180f, 1.4f))
            };

            explosions = new[]
            {
                CreateTone(1.85f, BuildExplosion(0.55f, 1.00f)),
                CreateTone(1.95f, BuildExplosion(1.37f, 0.90f)),
                CreateTone(1.75f, BuildExplosion(2.19f, 1.10f))
            };

            missileLaunch = CreateTone(1.15f, BuildMissileLaunch());
            flare = CreateTone(0.62f, BuildFlare());
            hitMarker = CreateTone(0.075f, BuildHitMarker());
            killConfirm = CreateTone(0.32f, BuildKillConfirm());
            playerHit = CreateTone(0.34f, BuildPlayerHit());
            reloadStart = CreateTone(0.22f, BuildReloadStart());
            reloadComplete = CreateTone(0.24f, BuildReloadComplete());
            missileAlert = CreateTone(0.085f, BuildMissileAlert());

            ui = CreateTone(0.055f, t =>
            {
                float env = MathF.Min(1f, t / 0.004f) * MathF.Exp(-t * 58f);
                float click = MathF.Exp(-t * 220f) * HashNoise(t * 28000f + 4.1f);
                return env * 0.28f * (MathF.Sin(MathHelper.TwoPi * 1040f * t)
                        + 0.38f * MathF.Sin(MathHelper.TwoPi * 1560f * t))
                    + click * 0.20f;
            });

            levelUp = CreateTone(0.88f, t =>
            {
                float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
                const float step = 0.135f;
                int index = Math.Min(notes.Length - 1, (int)(t / step));
                float local = t - index * step;
                float attack = MathF.Min(1f, local / 0.010f);
                float decay = index == notes.Length - 1 ? MathF.Exp(-local * 3.4f) : MathF.Exp(-local * 8.5f);
                float frequency = notes[index];
                return attack * decay * 0.32f
                    * (MathF.Sin(MathHelper.TwoPi * frequency * t)
                        + 0.30f * MathF.Sin(MathHelper.TwoPi * frequency * 2f * t)
                        + 0.12f * MathF.Sin(MathHelper.TwoPi * frequency * 1.5f * t));
            });

            lockTone = CreateTone(0.16f, t =>
            {
                // Crisp dual-pulse radar target lock chirp
                float p1 = t < 0.065f
                    ? MathF.Min(1f, t / 0.004f) * MathF.Exp(-t * 36f)
                        * MathF.Sin(MathHelper.TwoPi * 1380f * t)
                    : 0f;
                float p2 = t >= 0.072f
                    ? MathF.Min(1f, (t - 0.072f) / 0.004f) * MathF.Exp(-(t - 0.072f) * 28f)
                        * (MathF.Sin(MathHelper.TwoPi * 1960f * t)
                            + 0.25f * MathF.Sin(MathHelper.TwoPi * 3920f * t))
                    : 0f;
                return 0.36f * (p1 + p2);
            });

            playerDeath = CreateTone(2.85f, BuildPlayerDeath());
            bossWarning = CreateTone(2.4f, BuildBossWarning());
            introTheme = CreateTone(7.4f, BuildIntroTheme());
            introInstance = introTheme.CreateInstance();
            introInstance.Volume = 0.72f * MasterVolume;

            engineInstance = engine.CreateInstance();
            engineInstance.IsLooped = true;
            engineInstance.Volume = 0f;
            engineInstance.Play();

            turbineInstance = turbine.CreateInstance();
            turbineInstance.IsLooped = true;
            turbineInstance.Volume = 0f;
            turbineInstance.Play();

            afterburnerInstance = afterburner.CreateInstance();
            afterburnerInstance.IsLooped = true;
            afterburnerInstance.Volume = 0f;
            afterburnerInstance.Play();

            hangarInstance = hangarAmbience.CreateInstance();
            hangarInstance.IsLooped = true;
            hangarInstance.Volume = 0f;
            hangarInstance.Play();

            LoadSoundtrackTracks();
            Enabled = true;
        }
        catch (Exception)
        {
            // Audio is optional: a missing device must never stop the game.
            Disable();
        }
    }

    public void UpdateListener(Vector3 position, Vector3 right)
    {
        listenerPosition = position;
        if (right.LengthSquared() > 0.0001f)
            listenerRight = Vector3.Normalize(right);
    }

    public void UpdateEngine(float speedRatio, bool active, bool turbo = false, bool hangar = false)
    {
        if (!Enabled)
            return;

        speedRatio = MathHelper.Clamp(speedRatio, 0f, 1f);
        if (engineInstance is not null)
        {
            float targetVolume = active ? (0.18f + speedRatio * 0.28f) * MasterVolume : 0f;
            engineInstance.Volume = MathHelper.Lerp(engineInstance.Volume, targetVolume, 0.12f);
            engineInstance.Pitch = MathHelper.Clamp(-0.22f + speedRatio * 0.56f, -1f, 1f);
        }

        if (turbineInstance is not null)
        {
            float targetVolume = active ? (0.04f + speedRatio * 0.13f) * MasterVolume : 0f;
            turbineInstance.Volume = MathHelper.Lerp(turbineInstance.Volume, targetVolume, 0.10f);
            turbineInstance.Pitch = MathHelper.Clamp(-0.10f + speedRatio * 0.52f + (turbo ? 0.14f : 0f), -1f, 1f);
        }

        if (afterburnerInstance is not null)
        {
            float targetVolume = active && turbo ? 0.44f * MasterVolume : 0f;
            afterburnerInstance.Volume = MathHelper.Lerp(
                afterburnerInstance.Volume, targetVolume, turbo ? 0.22f : 0.10f);
            afterburnerInstance.Pitch = MathHelper.Clamp(0.02f + speedRatio * 0.18f, -1f, 1f);
        }

        if (hangarInstance is not null)
        {
            float targetVolume = hangar ? 0.16f * MasterVolume : 0f;
            hangarInstance.Volume = MathHelper.Lerp(hangarInstance.Volume, targetVolume, 0.06f);
        }
    }

    public void UpdateMissileWarning(bool hasIncomingMissile, float nearestDistance, float delta)
    {
        if (!Enabled || !hasIncomingMissile)
        {
            missileWarningCooldown = 0f;
            return;
        }

        missileWarningCooldown -= delta;
        if (missileWarningCooldown > 0f)
            return;

        float proximity = MathHelper.Clamp(1f - (nearestDistance - 120f) / 900f, 0f, 1f);
        float interval = MathHelper.Lerp(0.46f, 0.115f, proximity * proximity);
        float pitch = MathHelper.Lerp(0.0f, 0.26f, proximity);
        float volume = MathHelper.Lerp(0.38f, 0.62f, proximity);
        Play(missileAlert, volume, pitch, 0f);
        missileWarningCooldown = interval;
    }

    public void PlayAfterburnerIgnite() =>
        Play(afterburnerIgnite, 0.72f, (float)(random.NextDouble() * 0.08 - 0.04), 0f);

    public void PlayPlayerShot() =>
        PlayVariant(playerShots, 0.74f, -0.04f, 0.04f, 0f);

    public void PlayEnemyShot(Vector3 position) =>
        PlayVariantAt(enemyShots, position, 0.68f, -0.04f, 0.04f, 0f);

    public void PlayImpact(Vector3 position) =>
        PlayVariantAt(impacts, position, 0.78f, -0.06f, 0.08f, 0f);

    public void PlayHitMarker() =>
        Play(hitMarker, 0.54f, (float)(random.NextDouble() * 0.06 - 0.02), 0f);

    public void PlayKillConfirm() =>
        Play(killConfirm, 0.68f, 0f, 0f);

    public void PlayBossWarning() =>
        Play(bossWarning, 0.92f, 0f, 0f);

    public void PlayPlayerDeath() =>
        Play(playerDeath, 0.96f, 0f, 0f);

    public void PlayPlayerHit() =>
        Play(playerHit, 0.88f, (float)(random.NextDouble() * 0.10 - 0.05), 0f);

    public void PlayReloadStart() =>
        Play(reloadStart, 0.56f, 0f, 0f);

    public void PlayReloadComplete() =>
        Play(reloadComplete, 0.64f, 0f, 0f);

    public void PlayExplosion(Vector3 position) =>
        PlayVariantAt(explosions, position, 1.0f, -0.08f, 0.06f, 0f, 2900f);

    public void PlayMissileLaunch(Vector3 position) =>
        PlayAt(missileLaunch, position, 0.92f, (float)(random.NextDouble() * 0.08 - 0.04), 2400f);

    public void PlayFlare(Vector3 position) =>
        PlayAt(flare, position, 0.74f, 0.06f, 1600f);

    public void PlayUi() => Play(ui, 0.52f, 0f, 0f);

    public void PlayLevelUp() => Play(levelUp, 0.72f, 0f, 0f);

    public void PlayLock() => Play(lockTone, 0.58f, 0f, 0f);

    public void PlayIntro()
    {
        if (!Enabled || introInstance is null)
            return;
        try
        {
            introInstance.Stop();
            introInstance.Volume = 0.72f * MasterVolume;
            introInstance.Play();
        }
        catch (Exception)
        {
        }
    }

    public void StopIntro()
    {
        if (introInstance is null)
            return;
        try
        {
            introInstance.Stop();
        }
        catch (Exception)
        {
        }
    }

    private void PlayVariant(
        SoundEffect[] sounds, float volume, float pitchMin, float pitchMax, float pan)
    {
        if (!Enabled || sounds.Length == 0)
            return;

        float pitch = MathHelper.Lerp(pitchMin, pitchMax, (float)random.NextDouble());
        Play(sounds[random.Next(sounds.Length)], volume, pitch, pan);
    }

    private void PlayVariantAt(
        SoundEffect[] sounds, Vector3 position, float volume,
        float pitchMin, float pitchMax, float pan, float maxDistance = 2200f)
    {
        if (!Enabled || sounds.Length == 0)
            return;

        if (!TryGetSpatial(position, maxDistance, out float attenuation, out float spatialPan))
            return;

        float pitch = MathHelper.Lerp(pitchMin, pitchMax, (float)random.NextDouble());
        float finalPan = MathHelper.Clamp(spatialPan + pan, -1f, 1f);
        Play(sounds[random.Next(sounds.Length)], volume * attenuation, pitch, finalPan);
    }

    private void Play(SoundEffect? sound, float volume, float pitch, float pan)
    {
        if (!Enabled || sound is null)
            return;

        try
        {
            sound.Play(MathHelper.Clamp(volume * MasterVolume, 0f, 1f),
                MathHelper.Clamp(pitch, -1f, 1f),
                MathHelper.Clamp(pan, -1f, 1f));
        }
        catch (Exception exception) when (exception is InstancePlayLimitException
            or NoAudioHardwareException or InvalidOperationException
            or ObjectDisposedException)
        {
            // Too many voices or the device vanished: drop this sound, keep playing.
        }
    }

    private void PlayAt(
        SoundEffect? sound, Vector3 position, float volume, float pitch, float maxDistance = 2200f)
    {
        if (!Enabled || sound is null)
            return;

        if (!TryGetSpatial(position, maxDistance, out float attenuation, out float pan))
            return;

        Play(sound, volume * attenuation, pitch, pan);
    }

    private bool TryGetSpatial(Vector3 position, float maxDistance, out float attenuation, out float pan)
    {
        Vector3 offset = position - listenerPosition;
        float distance = offset.Length();
        attenuation = MathHelper.Clamp(1f - distance / maxDistance, 0f, 1f);
        attenuation *= attenuation;
        pan = 0f;
        if (attenuation <= 0.01f)
            return false;
        if (distance > 0.5f)
            pan = MathHelper.Clamp(
                Vector3.Dot(offset / distance, listenerRight) * 0.85f, -1f, 1f);
        return true;
    }

    // ---- Synthesis -------------------------------------------------------

    private static Func<float, float> BuildJetExhaustLoop()
    {
        float lp1 = 0f;
        float lp2 = 0f;
        float mid = 0f;
        return t =>
        {
            float n = HashNoise(t * 17300f + 1.3f);
            float a1 = 1f - MathF.Exp(-MathHelper.TwoPi * 240f / SampleRate);
            float a2 = 1f - MathF.Exp(-MathHelper.TwoPi * 520f / SampleRate);
            lp1 += a1 * (n - lp1);
            lp2 += a1 * (lp1 - lp2);
            mid += a2 * (n - mid);

            // Subtle twin-spool jet rumble + organic turbulent combustion flutter
            float mod = 0.88f + 0.08f * MathF.Sin(MathHelper.TwoPi * 2.5f * t)
                + 0.04f * MathF.Sin(MathHelper.TwoPi * 6.0f * t);
            float core = 0.16f * MathF.Sin(MathHelper.TwoPi * 54f * t)
                + 0.09f * MathF.Sin(MathHelper.TwoPi * 108f * t)
                + 0.04f * MathF.Sin(MathHelper.TwoPi * 162f * t);
            return (lp2 * 2.15f + (mid - lp1) * 0.45f + core) * mod;
        };
    }

    private static Func<float, float> BuildJetTurbineLoop()
    {
        float lpHi = 0f;
        float lpLo = 0f;
        return t =>
        {
            float n = HashNoise(t * 24100f + 7.9f);
            float aHi = 1f - MathF.Exp(-MathHelper.TwoPi * 2600f / SampleRate);
            float aLo = 1f - MathF.Exp(-MathHelper.TwoPi * 680f / SampleRate);
            lpHi += aHi * (n - lpHi);
            lpLo += aLo * (n - lpLo);
            float airRush = (lpHi - lpLo) * 1.15f;

            // Smooth compressor intake harmonics (not piercing)
            float whine = 0.11f * MathF.Sin(MathHelper.TwoPi * 940f * t)
                + 0.055f * MathF.Sin(MathHelper.TwoPi * 1410f * t)
                + 0.025f * MathF.Sin(MathHelper.TwoPi * 2350f * t);
            float mod = 0.90f + 0.10f * MathF.Sin(MathHelper.TwoPi * 3.5f * t);
            return (airRush + whine) * mod;
        };
    }

    private static Func<float, float> BuildAfterburnerLoop()
    {
        float low = 0f;
        float low2 = 0f;
        float crackLp = 0f;
        return t =>
        {
            float n = HashNoise(t * 31000f + 13.7f);
            float aLow = 1f - MathF.Exp(-MathHelper.TwoPi * 380f / SampleRate);
            float aCrack = 1f - MathF.Exp(-MathHelper.TwoPi * 1900f / SampleRate);
            low += aLow * (n - low);
            low2 += aLow * (low - low2);
            crackLp += aCrack * (n - crackLp);

            // Rocket-like shock-diamond crackle + deep sustained thrust roar
            float shock = MathF.Pow(MathF.Max(0f, HashNoise(t * 165f + 2.1f)), 6f) * (crackLp - low);
            float roar = low2 * 2.4f + (crackLp - low) * 0.72f;
            float sub = 0.24f * MathF.Sin(MathHelper.TwoPi * 48f * t)
                + 0.14f * MathF.Sin(MathHelper.TwoPi * 96f * t);
            float flutter = 0.86f + 0.14f * MathF.Sin(MathHelper.TwoPi * 11f * t);
            return (roar + shock * 2.2f + sub) * flutter;
        };
    }

    private static Func<float, float> BuildHangarAmbienceLoop()
    {
        float lp1 = 0f;
        float lp2 = 0f;
        return t =>
        {
            float n = HashNoise(t * 11200f + 5.4f);
            float a = 1f - MathF.Exp(-MathHelper.TwoPi * 165f / SampleRate);
            lp1 += a * (n - lp1);
            lp2 += a * (lp1 - lp2);
            float hum = 0.14f * MathF.Sin(MathHelper.TwoPi * 60f * t)
                + 0.08f * MathF.Sin(MathHelper.TwoPi * 120f * t)
                + 0.04f * MathF.Sin(MathHelper.TwoPi * 180f * t);
            float drift = 0.88f + 0.12f * MathF.Sin(MathHelper.TwoPi * 0.333f * t);
            return (lp2 * 1.45f + hum) * drift;
        };
    }

    private static Func<float, float> BuildAfterburnerIgnite()
    {
        float lp = 0f;
        return t =>
        {
            float n = HashNoise(t * 22400f + 9.2f);
            float cutoff = 320f + 1600f * MathF.Exp(-t * 5.5f);
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * cutoff / SampleRate);
            lp += alpha * (n - lp);

            // Ignition punch (sub-bass thump + air burst + roaring bloom)
            float boomFreq = 92f - 48f * MathF.Min(t * 2.4f, 1f);
            float boom = MathF.Min(1f, t / 0.008f) * MathF.Exp(-t * 4.2f)
                * MathF.Sin(MathHelper.TwoPi * boomFreq * t);
            float whoosh = MathF.Min(1f, t / 0.045f) * MathF.Exp(-t * 3.1f) * lp * 1.45f;
            float crack = MathF.Exp(-t * 36f) * n * 0.45f;
            return 0.62f * boom + 0.58f * whoosh + crack;
        };
    }

    private static Func<float, float> BuildAutocannon(float pitchScale, float seed)
    {
        float lp = 0f;
        float hpLow = 0f;
        return t =>
        {
            float n = HashNoise(t * 29000f + seed * 41.3f);
            float aLp = 1f - MathF.Exp(-MathHelper.TwoPi * 1650f / SampleRate);
            float aHp = 1f - MathF.Exp(-MathHelper.TwoPi * 580f / SampleRate);
            lp += aLp * (n - lp);
            hpLow += aHp * (n - hpLow);

            // Punchy 20mm/30mm autocannon: crisp transient + low chest thump + metallic bolt clack
            float muzzleCrack = MathF.Exp(-t * 145f) * (n - hpLow * 0.5f);
            float thumpPhase = MathHelper.TwoPi * (195f * pitchScale)
                * (1f - MathF.Exp(-24f * t)) / 24f;
            float thump = MathF.Sin(thumpPhase) * MathF.Exp(-t * 28f);
            float punch = MathF.Sin(MathHelper.TwoPi * (92f * pitchScale) * t)
                * MathF.Exp(-t * 36f);
            float bolt = MathF.Sin(MathHelper.TwoPi * (2350f * pitchScale) * t)
                * MathF.Exp(-t * 115f);
            float blastTail = lp * MathF.Exp(-t * 17f);

            return 0.64f * muzzleCrack + 0.56f * thump + 0.34f * punch
                + 0.16f * bolt + 0.42f * blastTail;
        };
    }

    private static Func<float, float> BuildEnemyCannon(float startHz, float seed)
    {
        float low = 0f;
        return t =>
        {
            float noise = HashNoise(t * 19000f + seed * 51.7f);
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * 680f / SampleRate);
            low += alpha * (noise - low);

            float click = MathF.Exp(-t * 135f) * noise;
            float phase = MathHelper.TwoPi
                * startHz * (1f - MathF.Exp(-12f * t)) / 12f;
            float body = MathF.Sin(phase) + 0.28f * MathF.Sin(phase * 1.5f);
            float thump = MathF.Sin(MathHelper.TwoPi * 88f * t) * MathF.Exp(-t * 16f);
            float tail = low * MathF.Exp(-t * 5.2f);

            return 0.44f * click + 0.32f * body * MathF.Exp(-t * 14f)
                + 0.34f * thump + 0.44f * tail;
        };
    }

    private static Func<float, float> BuildImpact(float frequency, float seed)
    {
        float lp = 0f;
        return t =>
        {
            float noise = HashNoise(t * 16500f + seed * 23.3f);
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * 1900f / SampleRate);
            lp += alpha * (noise - lp);

            float metal = MathF.Sin(MathHelper.TwoPi * frequency * t)
                + 0.55f * MathF.Sin(MathHelper.TwoPi * frequency * 1.41f * t)
                + 0.30f * MathF.Sin(MathHelper.TwoPi * frequency * 2.18f * t);
            float thud = MathF.Sin(MathHelper.TwoPi * 140f * t) * MathF.Exp(-t * 32f);
            return 0.45f * MathF.Exp(-t * 28f) * metal
                + 0.42f * MathF.Exp(-t * 42f) * lp
                + 0.30f * thud;
        };
    }

    private static Func<float, float> BuildHitMarker()
    {
        return t =>
        {
            float attack = MathF.Min(1f, t / 0.002f);
            float tick = attack * MathF.Exp(-t * 95f)
                * (MathF.Sin(MathHelper.TwoPi * 2480f * t)
                    + 0.45f * MathF.Sin(MathHelper.TwoPi * 3720f * t));
            float snap = MathF.Exp(-t * 260f) * HashNoise(t * 32000f + 1.1f);
            return 0.42f * tick + 0.22f * snap;
        };
    }

    private static Func<float, float> BuildKillConfirm()
    {
        return t =>
        {
            // Two-note crisp tactical kill confirmation + subtle low punch
            float p1 = t < 0.085f
                ? MathF.Min(1f, t / 0.004f) * MathF.Exp(-t * 26f)
                    * (MathF.Sin(MathHelper.TwoPi * 880f * t)
                        + 0.35f * MathF.Sin(MathHelper.TwoPi * 1760f * t))
                : 0f;
            float p2 = t >= 0.075f
                ? MathF.Min(1f, (t - 0.075f) / 0.004f) * MathF.Exp(-(t - 0.075f) * 14f)
                    * (MathF.Sin(MathHelper.TwoPi * 1318.5f * t)
                        + 0.32f * MathF.Sin(MathHelper.TwoPi * 2637f * t))
                : 0f;
            float punch = MathF.Exp(-t * 22f) * MathF.Sin(MathHelper.TwoPi * 110f * t);
            return 0.36f * (p1 + p2) + 0.18f * punch;
        };
    }

    private static Func<float, float> BuildPlayerHit()
    {
        float lp = 0f;
        return t =>
        {
            float n = HashNoise(t * 21000f + 6.7f);
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * 950f / SampleRate);
            lp += alpha * (n - lp);

            // Heavy cockpit fuselage impact clang + low hull shudder
            float hullThud = MathF.Sin(MathHelper.TwoPi * (115f - 55f * MathF.Min(t * 3f, 1f)) * t)
                * MathF.Exp(-t * 14f);
            float clang = (MathF.Sin(MathHelper.TwoPi * 410f * t)
                    + 0.6f * MathF.Sin(MathHelper.TwoPi * 635f * t)
                    + 0.35f * MathF.Sin(MathHelper.TwoPi * 980f * t))
                * MathF.Exp(-t * 22f);
            float crunch = lp * MathF.Exp(-t * 18f);
            return 0.65f * hullThud + 0.35f * clang + 0.45f * crunch;
        };
    }

    private static Func<float, float> BuildReloadStart()
    {
        return t =>
        {
            // Mechanical magazine latch unlock + servo whirr
            float latch = MathF.Exp(-t * 95f) * HashNoise(t * 24000f + 2.3f)
                + MathF.Exp(-t * 55f) * MathF.Sin(MathHelper.TwoPi * 620f * t);
            float slide = t > 0.06f
                ? MathF.Exp(-(t - 0.06f) * 32f)
                    * MathF.Sin(MathHelper.TwoPi * (320f + (t - 0.06f) * 900f) * t)
                : 0f;
            return 0.38f * latch + 0.24f * slide;
        };
    }

    private static Func<float, float> BuildReloadComplete()
    {
        return t =>
        {
            // Crisp two-stage metallic bolt rack "CH-CHAK" + ready ping
            float clack1 = MathF.Exp(-t * 110f) * HashNoise(t * 27000f + 8.1f)
                + MathF.Exp(-t * 65f) * MathF.Sin(MathHelper.TwoPi * 840f * t);
            float clack2 = t >= 0.075f
                ? MathF.Exp(-(t - 0.075f) * 85f) * HashNoise(t * 30000f + 3.4f)
                    + MathF.Exp(-(t - 0.075f) * 42f) * MathF.Sin(MathHelper.TwoPi * 1240f * t)
                : 0f;
            float readyPing = t >= 0.10f
                ? MathF.Exp(-(t - 0.10f) * 28f) * MathF.Sin(MathHelper.TwoPi * 1760f * t)
                : 0f;
            return 0.34f * clack1 + 0.40f * clack2 + 0.18f * readyPing;
        };
    }

    private static Func<float, float> BuildMissileAlert()
    {
        return t =>
        {
            // Iconic RWR cockpit radar warning beep (crisp square-ish tone with soft edges)
            float env = MathF.Min(1f, t / 0.004f) * MathF.Min(1f, (0.085f - t) / 0.010f);
            float tone = MathF.Sin(MathHelper.TwoPi * 1880f * t)
                + 0.28f * MathF.Sin(MathHelper.TwoPi * 5640f * t);
            return env * 0.34f * tone;
        };
    }

    private static Func<float, float> BuildExplosion(float seed, float pitchScale)
    {
        float low1 = 0f;
        float low2 = 0f;
        float mid = 0f;
        return t =>
        {
            float noise = HashNoise(t * 13500f + seed * 19.7f);
            float cutoff = (760f * MathF.Exp(-t * 2.4f) + 125f) * pitchScale;
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * cutoff / SampleRate);
            low1 += alpha * (noise - low1);
            low2 += alpha * (low1 - low2);

            float aMid = 1f - MathF.Exp(-MathHelper.TwoPi * 1850f / SampleRate);
            mid += aMid * (noise - mid);

            // Multi-stage explosion: supersonic crack + deep chest sub + rolling fireball + debris
            float subFreq = (72f - 44f * MathF.Min(t * 1.15f, 1f)) * pitchScale;
            float sub = MathF.Sin(MathHelper.TwoPi * subFreq * t) * MathF.Exp(-t * 1.85f);
            float crack = MathF.Exp(-t * 32f) * HashNoise(t * 24000f + seed);
            float fireball = low2 * 1.55f * MathF.Exp(-t * 1.65f);
            float debris = (mid - low1) * 0.45f * MathF.Exp(-t * 3.8f)
                * (0.65f + 0.35f * MathF.Sin(MathHelper.TwoPi * 23f * t + seed));

            return 0.92f * fireball + 0.56f * sub + 0.48f * crack + debris;
        };
    }

    private static Func<float, float> BuildMissileLaunch()
    {
        float low = 0f;
        float hi = 0f;
        return t =>
        {
            float noise = HashNoise(t * 14500f + 3.7f);
            float aLow = 1f - MathF.Exp(-MathHelper.TwoPi * (420f + 2400f * MathF.Min(t, 0.8f)) / SampleRate);
            float aHi = 1f - MathF.Exp(-MathHelper.TwoPi * 3800f / SampleRate);
            low += aLow * (noise - low);
            hi += aHi * (noise - hi);

            float igniteThump = MathF.Exp(-t * 18f)
                * MathF.Sin(MathHelper.TwoPi * (145f - 65f * MathF.Min(t * 4f, 1f)) * t);
            float ignitePop = MathF.Exp(-t * 26f) * noise;
            float whooshEnv = MathF.Min(1f, t / 0.05f) * MathF.Exp(-t * 2.2f);
            float streak = (hi - low) * 0.55f * MathF.Exp(-t * 2.9f);
            float rumble = MathF.Sin(MathHelper.TwoPi * (115f * t + 140f * t * t)) * whooshEnv;

            return 0.52f * igniteThump + 0.48f * ignitePop
                + whooshEnv * (0.62f * low + 0.24f * rumble) + streak;
        };
    }

    private static Func<float, float> BuildFlare()
    {
        float low = 0f;
        return t =>
        {
            float noise = HashNoise(t * 16500f + 8.3f);
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * 2400f / SampleRate);
            low += alpha * (noise - low);
            float hiss = noise - low;

            // Staggered triple countermeasure dispenser pops + sizzling magnesium flare burn
            float pop1 = MathF.Exp(-t * 70f);
            float pop2 = t > 0.065f ? MathF.Exp(-(t - 0.065f) * 70f) : 0f;
            float pop3 = t > 0.130f ? MathF.Exp(-(t - 0.130f) * 70f) : 0f;
            float pops = (pop1 + pop2 * 0.85f + pop3 * 0.72f)
                * (0.45f * noise + 0.35f * MathF.Sin(MathHelper.TwoPi * 290f * t));
            float spark = MathF.Pow(MathF.Max(0f, HashNoise(t * 43f + 5.1f)), 12f);

            return pops + MathF.Exp(-t * 5.0f) * (0.42f * hiss + 0.16f * low)
                + 0.46f * MathF.Exp(-t * 3.0f) * spark;
        };
    }

    private static Func<float, float> BuildBossWarning()
    {
        return t =>
        {
            // Deep cinematic brass war-horn + urgent dual-tone boss alert siren
            float hornEnv = MathF.Min(1f, t / 0.14f) * MathF.Exp(-t * 0.65f);
            float horn = hornEnv * (0.48f * MathF.Sin(MathHelper.TwoPi * 55f * t)
                + 0.34f * MathF.Sin(MathHelper.TwoPi * 110f * t)
                + 0.22f * MathF.Sin(MathHelper.TwoPi * 165f * t)
                + 0.12f * MathF.Sin(MathHelper.TwoPi * 220f * t));

            float sirenCycle = (t * 2.5f) % 1f;
            float sirenFreq = sirenCycle < 0.5f ? 620f : 440f;
            float sirenEnv = MathF.Min(1f, t / 0.08f) * MathHelper.Clamp((2.35f - t) / 0.35f, 0f, 1f);
            float siren = sirenEnv * 0.24f * MathF.Sin(MathHelper.TwoPi * sirenFreq * t);
            return horn + siren;
        };
    }

    private static Func<float, float> BuildPlayerDeath()
    {
        float lp1 = 0f;
        float lp2 = 0f;
        return t =>
        {
            float n = HashNoise(t * 18500f + 4.3f);
            float cutoff = 1200f * MathF.Exp(-t * 1.6f) + 140f;
            float a = 1f - MathF.Exp(-MathHelper.TwoPi * cutoff / SampleRate);
            lp1 += a * (n - lp1);
            lp2 += a * (lp1 - lp2);

            // Massive initial hull detonation + tumbling metal + descending turbine power-down
            float boom = MathF.Sin(MathHelper.TwoPi * (82f - 50f * MathF.Min(t * 0.9f, 1f)) * t)
                * MathF.Exp(-t * 1.35f);
            float fireball = lp2 * 1.45f * MathF.Exp(-t * 1.15f);
            float powerDownPitch = 520f * MathF.Exp(-t * 1.1f) + 68f;
            float turbineDie = 0.22f * MathF.Sin(MathHelper.TwoPi * powerDownPitch * t)
                * MathF.Exp(-t * 0.95f) * MathF.Min(1f, t / 0.12f);

            // 3 urgent cockpit "SYSTEM FAILURE" warning tones
            float alarm = 0f;
            for (int k = 0; k < 3; k++)
            {
                float at = t - (0.35f + k * 0.42f);
                if (at >= 0f && at < 0.18f)
                {
                    float env = MathF.Min(1f, at / 0.008f) * MathF.Min(1f, (0.18f - at) / 0.015f);
                    alarm += env * 0.24f * (MathF.Sin(MathHelper.TwoPi * 740f * at)
                        + 0.35f * MathF.Sin(MathHelper.TwoPi * 1110f * at));
                }
            }

            return 0.72f * fireball + 0.58f * boom + turbineDie + alarm;
        };
    }

    private static Func<float, float> BuildIntroTheme()
    {
        float lpAir = 0f;
        return t =>
        {
            float masterIn = MathHelper.Clamp(t / 0.9f, 0f, 1f);
            float masterOut = MathHelper.Clamp((7.35f - t) / 1.15f, 0f, 1f);
            float master = masterIn * masterIn * masterOut;

            float sub = 0.30f * MathF.Sin(MathHelper.TwoPi * 55f * t)
                + 0.16f * MathF.Sin(MathHelper.TwoPi * 82.41f * t)
                + 0.12f * MathF.Sin(MathHelper.TwoPi * 110f * t);

            float rise = MathHelper.Clamp(t / 2.65f, 0f, 1f);
            float riseEnv = t < 2.65f
                ? rise * rise * 0.42f
                : MathF.Exp(-(t - 2.65f) * 1.45f) * 0.46f;
            float noise = HashNoise(t * 7400f + 1.9f);
            float cutoff = 260f + rise * 2200f;
            float alpha = 1f - MathF.Exp(-MathHelper.TwoPi * cutoff / SampleRate);
            lpAir += alpha * (noise - lpAir);
            float turbinePitch = 340f + 420f * rise * rise;
            float turbineWhine = 0.08f * MathF.Sin(MathHelper.TwoPi * turbinePitch * t) * riseEnv;

            float chord = 0f;
            if (t >= 2.60f)
            {
                float ct = t - 2.60f;
                float hitAttack = MathHelper.Clamp(ct / 0.045f, 0f, 1f);
                float hitBoom = hitAttack * MathF.Exp(-ct * 2.2f)
                    * 0.52f * MathF.Sin(MathHelper.TwoPi * (66f - 18f * MathF.Min(ct, 1f)) * ct);

                float padAttack = MathHelper.Clamp(ct / 0.28f, 0f, 1f);
                float padDecay = MathF.Exp(-ct * 0.34f);
                float shimmer = 0.90f + 0.10f * MathF.Sin(MathHelper.TwoPi * 2.4f * ct);
                float harmony = 0.22f * MathF.Sin(MathHelper.TwoPi * 220f * t)
                    + 0.16f * MathF.Sin(MathHelper.TwoPi * 261.63f * t)
                    + 0.18f * MathF.Sin(MathHelper.TwoPi * 329.63f * t)
                    + 0.11f * MathF.Sin(MathHelper.TwoPi * 493.88f * t)
                    + 0.08f * MathF.Sin(MathHelper.TwoPi * 659.25f * t);
                chord = hitBoom + padAttack * padDecay * shimmer * harmony;
            }

            return master * (sub + riseEnv * lpAir * 0.65f + turbineWhine + chord);
        };
    }

    private static SoundEffect CreateSeamlessNoiseLoop(float duration, Func<float, float> generator)
    {
        // Generate an extra crossfade tail so filtered broadband noise loops with zero click.
        int frames = Math.Max(1, (int)(SampleRate * duration));
        int xfade = Math.Min(frames / 5, SampleRate / 4);
        int totalFrames = frames + xfade;
        float[] raw = new float[totalFrames];
        for (int i = 0; i < totalFrames; i++)
            raw[i] = generator(i / (float)SampleRate);

        byte[] buffer = new byte[frames * 2];
        for (int frame = 0; frame < frames; frame++)
        {
            float value = raw[frame];
            if (frame < xfade)
            {
                float blend = frame / (float)xfade;
                value = value * blend + raw[frames + frame] * (1f - blend);
            }
            value = MathF.Tanh(value * 1.05f);
            short sample = (short)(value * 0.90f * short.MaxValue);
            buffer[frame * 2] = (byte)(sample & 0xFF);
            buffer[frame * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return new SoundEffect(buffer, SampleRate, AudioChannels.Mono);
    }

    private static SoundEffect CreateTone(float duration, Func<float, float> generator)
    {
        return CreateTone(duration, generator, true);
    }

    private static SoundEffect CreateTone(
        float duration, Func<float, float> generator, bool fadeEdges)
    {
        int frames = Math.Max(1, (int)(SampleRate * duration));
        int fadeFrames = Math.Max(1, SampleRate / 400);
        byte[] buffer = new byte[frames * 2];
        for (int frame = 0; frame < frames; frame++)
        {
            float t = frame / (float)SampleRate;
            float value = MathF.Tanh(generator(t) * 1.05f);
            if (fadeEdges)
            {
                if (frame < fadeFrames)
                    value *= frame / (float)fadeFrames;
                int remaining = frames - 1 - frame;
                if (remaining < fadeFrames)
                    value *= remaining / (float)fadeFrames;
            }

            short sample = (short)(value * 0.92f * short.MaxValue);
            buffer[frame * 2] = (byte)(sample & 0xFF);
            buffer[frame * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return new SoundEffect(buffer, SampleRate, AudioChannels.Mono);
    }

    private static float HashNoise(float seed)
    {
        float value = MathF.Sin(seed * 12.9898f) * 43758.5453f;
        return (value - MathF.Floor(value)) * 2f - 1f;
    }

    private void Disable()
    {
        Enabled = false;
        engineInstance?.Stop();
        engineInstance?.Dispose();
        engineInstance = null;
        turbineInstance?.Stop();
        turbineInstance?.Dispose();
        turbineInstance = null;
        afterburnerInstance?.Stop();
        afterburnerInstance?.Dispose();
        afterburnerInstance = null;
        hangarInstance?.Stop();
        hangarInstance?.Dispose();
        hangarInstance = null;
        introInstance?.Stop();
        introInstance?.Dispose();
        introInstance = null;

        engine?.Dispose();
        engine = null;
        turbine?.Dispose();
        turbine = null;
        afterburner?.Dispose();
        afterburner = null;
        hangarAmbience?.Dispose();
        hangarAmbience = null;
        afterburnerIgnite?.Dispose();
        afterburnerIgnite = null;

        DisposeAll(playerShots);
        playerShots = Array.Empty<SoundEffect>();
        DisposeAll(enemyShots);
        enemyShots = Array.Empty<SoundEffect>();
        DisposeAll(impacts);
        impacts = Array.Empty<SoundEffect>();
        DisposeAll(explosions);
        explosions = Array.Empty<SoundEffect>();

        missileLaunch?.Dispose();
        missileLaunch = null;
        flare?.Dispose();
        flare = null;
        hitMarker?.Dispose();
        hitMarker = null;
        killConfirm?.Dispose();
        killConfirm = null;
        playerHit?.Dispose();
        playerHit = null;
        reloadStart?.Dispose();
        reloadStart = null;
        reloadComplete?.Dispose();
        reloadComplete = null;
        missileAlert?.Dispose();
        missileAlert = null;
        ui?.Dispose();
        ui = null;
        levelUp?.Dispose();
        levelUp = null;
        lockTone?.Dispose();
        lockTone = null;
        playerDeath?.Dispose();
        playerDeath = null;
        bossWarning?.Dispose();
        bossWarning = null;
        introTheme?.Dispose();
        introTheme = null;
        for (int i = 0; i < musicInstances.Length; i++)
        {
            musicInstances[i]?.Stop();
            musicInstances[i]?.Dispose();
            musicInstances[i] = null;
            musicTracks[i]?.Dispose();
            musicTracks[i] = null;
            musicVolumes[i] = 0f;
        }
    }

    private void LoadSoundtrackTracks()
    {
        (MusicTrack Track, string File)[] files =
        {
            (MusicTrack.Intro, "intro_theme"),
            (MusicTrack.Lobby, "lobby_theme"),
            (MusicTrack.Combat, "combat_theme"),
            (MusicTrack.SnowCombat, "snow_theme"),
            (MusicTrack.SpaceCombat, "space_theme"),
            (MusicTrack.Boss, "boss_theme"),
            (MusicTrack.BossSnow, "boss_snow_theme"),
            (MusicTrack.BossSpace, "boss_space_theme"),
            (MusicTrack.WarpVictory, "warp_victory")
        };

        string musicDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Music");
        foreach ((MusicTrack track, string name) in files)
        {
            // La musica se distribuye en OGG (comprimida); se acepta WAV como alternativa.
            string oggPath = Path.Combine(musicDir, name + ".ogg");
            string wavPath = Path.Combine(musicDir, name + ".wav");
            try
            {
                SoundEffect sfx;
                if (File.Exists(oggPath))
                    sfx = LoadOggSoundEffect(oggPath);
                else if (File.Exists(wavPath))
                {
                    using FileStream stream = File.OpenRead(wavPath);
                    sfx = SoundEffect.FromStream(stream);
                }
                else
                    continue;
                SoundEffectInstance inst = sfx.CreateInstance();
                inst.IsLooped = true;
                inst.Volume = 0f;
                int idx = (int)track;
                musicTracks[idx] = sfx;
                musicInstances[idx] = inst;
                musicVolumes[idx] = 0f;
            }
            catch (Exception)
            {
                // Ignore missing/unreadable optional soundtrack file
            }
        }
    }

    // Decodifica un OGG Vorbis completo a PCM de 16 bits para crear un SoundEffect en bucle.
    private static SoundEffect LoadOggSoundEffect(string path)
    {
        using var vorbis = new NVorbis.VorbisReader(path);
        int channels = vorbis.Channels;
        if (channels is < 1 or > 2)
            throw new InvalidDataException($"OGG con {channels} canales no admitido: {path}");
        long totalFloats = vorbis.TotalSamples * channels;
        if (totalFloats <= 0 || totalFloats > int.MaxValue / 2)
            throw new InvalidDataException($"Duracion OGG no valida: {path}");

        var pcm = new byte[totalFloats * 2];
        var buffer = new float[vorbis.SampleRate * channels];
        int written = 0;
        int read;
        while ((read = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read && written < pcm.Length; i++)
            {
                short sample = (short)(Math.Clamp(buffer[i], -1f, 1f) * short.MaxValue);
                pcm[written++] = (byte)sample;
                pcm[written++] = (byte)(sample >> 8);
            }
        }
        // El conteo de muestras debe ser multiplo del tamano de bloque (2 bytes por canal).
        int blockAlign = 2 * channels;
        int length = written - written % blockAlign;
        return new SoundEffect(pcm, 0, length, vorbis.SampleRate,
            channels == 2 ? AudioChannels.Stereo : AudioChannels.Mono, 0, 0);
    }

    public void UpdateMusic(MusicTrack desired, float delta, bool ducked = false)
    {
        if (!Enabled)
            return;

        float fadeSpeed = 1.35f;
        for (int i = 1; i < musicInstances.Length; i++)
        {
            SoundEffectInstance? inst = musicInstances[i];
            if (inst is null)
                continue;

            float baseTarget = (MusicTrack)i switch
            {
                MusicTrack.Intro => 0.44f,
                MusicTrack.Lobby => 0.34f,
                MusicTrack.Combat => 0.33f,
                MusicTrack.SnowCombat => 0.36f,
                MusicTrack.SpaceCombat => 0.36f,
                MusicTrack.Boss => 0.40f,
                MusicTrack.BossSnow => 0.40f,
                MusicTrack.BossSpace => 0.40f,
                MusicTrack.WarpVictory => 0.44f,
                _ => 0f
            };
            float target = (i == (int)desired)
                ? (ducked ? baseTarget * 0.38f : baseTarget)
                : 0f;

            float cur = musicVolumes[i];
            if (cur < target)
                cur = MathF.Min(target, cur + fadeSpeed * delta);
            else if (cur > target)
                cur = MathF.Max(target, cur - fadeSpeed * delta);
            musicVolumes[i] = cur;

            try
            {
                if (cur > 0.004f)
                {
                    if (inst.State != SoundState.Playing)
                        inst.Play();
                    inst.Volume = MathHelper.Clamp(cur * MasterVolume, 0f, 1f);
                }
                else if (inst.State == SoundState.Playing)
                {
                    inst.Volume = 0f;
                    inst.Pause();
                }
            }
            catch (Exception)
            {
                // Ignore transient audio device errors
            }
        }
    }

    private static void DisposeAll(SoundEffect[] sounds)
    {
        foreach (SoundEffect sound in sounds)
            sound.Dispose();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Disable();
    }
}
