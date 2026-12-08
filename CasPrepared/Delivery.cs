#if !STANDALONE
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using Together;
#endif
using CUCoreLib.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace CasPrepared
{
    /// <summary>
    /// The Corporation teleports the supply crate in. Timeline from the purchase:
    /// a voice line at the drop point (typed like the watch or the rangefinder), and when it is fully typed
    /// the teleport sound with lightning and a contracting distortion. <see cref="LeadSeconds"/> later a bright
    /// light, the crate appears in it, the light fades, and the sparks go last when the sound ends.
    /// The host (or single player) owns the timer and spawns the crate; every machine plays the effect itself.
    /// </summary>
    internal static class Delivery
    {
        /// <summary>Host -> clients, visual only. Clients without it (1.2) simply get the crate without the effect.</summary>
        public const string Channel = "casprepared.delivery";
        /// <summary>From the start of the sound to the crate appearing.</summary>
        public const float LeadSeconds = 3.7f;
        /// <summary>Length of the teleport sound; the sparks end with it.</summary>
        public const float SoundSeconds = 6f;
        /// <summary>Talker types 18 characters per second.</summary>
        private const float TypeSpeed = 18f;

        private sealed class Job
        {
            public Vector2 Pos;
            public float Due;
            public int Depth;
            public Body Body;
            public Action<Vector2> Spawn;
        }

        private static readonly List<Job> Jobs = new List<Job>();

        public static bool Enabled => ModConfig.DeliveryEffects.Value;

        public static void Init()
        {
#if !STANDALONE
            MultiplayerApi.RegisterClientHandler(Channel, OnMessage);
#endif
        }

        /// <summary>
        /// Spawns via <paramref name="spawn"/> at the body's current position: right away with the effect off,
        /// otherwise after the voice line and the teleport effect.
        /// </summary>
        /// <summary>Who called the crate (multiplayer): only they see the line; the crate glows in their colour.</summary>
        public sealed class Owner
        {
            public uint Id { get; set; }
            public Color? Color { get; set; }
        }

        public static void Send(Body body, bool repeat, int specimen, Action<Vector2> spawn, Owner owner = null)
        {
            Vector2 pos = body.transform.position;
            if (!Enabled)
            {
                spawn(pos);
                return;
            }

            int line = PickLine(repeat, specimen);
            string text = LineText(repeat, line, specimen);
            float delay = TypingSeconds(text) + LeadSeconds;
            var color = owner?.Color;
            Play(pos, owner == null || IsLocalPlayer(owner.Id) ? text : null, delay, color);
#if !STANDALONE
            if (Net.IsRunning && Net.IsServer)
            {
                var msg = new JObject
                {
                    ["x"] = pos.x,
                    ["y"] = pos.y,
                    ["repeat"] = repeat,
                    ["line"] = line,
                    ["id"] = specimen,
                    ["delay"] = delay,
                    ["owner"] = owner != null ? (long)owner.Id : -1L
                };
                if (color.HasValue) msg["color"] = ColorUtility.ToHtmlStringRGB(color.Value);
                MultiplayerApi.Broadcast(Channel, msg);
            }
#endif
            Jobs.Add(new Job { Pos = pos, Due = Time.realtimeSinceStartup + delay, Depth = Depth, Body = body, Spawn = spawn });
        }

        /// <summary>Effect only, in front of the player (casprep fx): no crate, nothing sent to others.</summary>
        public static bool Preview(bool repeat)
        {
            var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body == null) return false;
            float side = body.transform.localScale.x < 0f ? -1f : 1f;
            Vector2 pos = (Vector2)body.transform.position + new Vector2(side * 3f, 0f);
            int id = WoundView.specimenId;
            string text = LineText(repeat, PickLine(repeat, id), id);
            Color? color = null;
#if !STANDALONE
            if (Net.IsRunning && ScavPlayer.LocalPlayer != null) color = PlayerColor(ScavPlayer.LocalPlayer);
#endif
            Play(pos, text, TypingSeconds(text) + LeadSeconds, color);
            return true;
        }

        public static void Tick()
        {
            if (Jobs.Count == 0) return;
            var world = WorldGeneration.world;
            float now = Time.realtimeSinceStartup;
            for (int i = Jobs.Count - 1; i >= 0; i--)
            {
                var job = Jobs[i];
                if (now < job.Due) continue;
                if (world == null || world.generatingWorld) continue; // wait for the layer to finish loading
                Jobs.RemoveAt(i);

                var pos = job.Pos;
                if (job.Depth != Depth)
                {
                    // the player left the layer during the effect: deliver to them instead of the old drop point
                    if (job.Body == null || !job.Body.alive)
                    {
                        Plugin.Logger.LogWarning("Supply crate dropped: the player left the layer and is not in the world.");
                        continue;
                    }
                    pos = job.Body.transform.position;
                }
                try
                {
                    job.Spawn(pos);
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Supply crate spawn failed: " + e);
                }
            }
        }

        private static int Depth => WorldGeneration.world != null ? WorldGeneration.world.biomeDepth : -1;

        private static float TypingSeconds(string text) => (text ?? string.Empty).Length / TypeSpeed;

#if !STANDALONE
        private static void OnMessage(JToken p)
        {
            if (p == null || Net.IsServer) return;
            try
            {
                var pos = new Vector2(p.Value<float>("x"), p.Value<float>("y"));
                bool repeat = p.Value<bool>("repeat");
                int id = p.Value<int>("id");
                // only the player who called the crate sees the line (in their own language);
                // the host's timing keeps the crate in sync
                long owner = p.Value<long?>("owner") ?? -1L;
                string text = owner >= 0 && IsLocalPlayer((uint)owner) ? LineText(repeat, p.Value<int>("line"), id) : null;
                Color? color = null;
                var hex = p.Value<string>("color");
                if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString("#" + hex, out var parsed)) color = parsed;
                Play(pos, text, p.Value<float>("delay"), color);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Bad delivery message: " + e.Message);
            }
        }
#endif

        private static bool IsLocalPlayer(uint id)
        {
#if STANDALONE
            return true;
#else
            if (!Net.IsRunning) return true;
            var local = ScavPlayer.LocalPlayer;
            return local != null && local.playerId.id == id;
#endif
        }

#if !STANDALONE
        /// <summary>The player's Together colour (name tag / chat); null while it is still the unset black.</summary>
        internal static Color? PlayerColor(ScavPlayer plr)
        {
            if (plr == null) return null;
            Color c = plr.playerColor;
            return Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < 0.1f ? (Color?)null : c;
        }
#endif

        // ---- lines ----

        private static string[] Lines(bool repeat) => repeat ? Text.DeliveryRepeatLines : Text.DeliveryFirstLines;

        /// <summary>Random line; lines with the subject number only when the number is known.</summary>
        private static int PickLine(bool repeat, int specimen)
        {
            var lines = Lines(repeat);
            var pool = new List<int>();
            for (int i = 0; i < lines.Length; i++)
                if (specimen > 0 || !lines[i].Contains("{0}")) pool.Add(i);
            return pool.Count > 0 ? pool[UnityEngine.Random.Range(0, pool.Count)] : 0;
        }

        private static string LineText(bool repeat, int line, int specimen)
        {
            var lines = Lines(repeat);
            if (line < 0 || line >= lines.Length) line = 0;
            return Text.F(lines[line], "#" + specimen);
        }

        // ---- effect ----

        // ---- crates that arrive by teleport (matched on every machine by place and time) ----

        private struct Drop
        {
            public Vector2 Pos;
            public float At;
        }

        private static readonly List<Drop> Drops = new List<Drop>();
        private const float DropMatchDistance = 2.5f;

        /// <summary>A crate is expected here after <paramref name="delay"/> seconds (this machine's effect).</summary>
        private static void ExpectDrop(Vector2 pos, float delay) =>
            Drops.Add(new Drop { Pos = pos, At = Time.realtimeSinceStartup + delay });

        /// <summary>True once for a crate that appears where and when an effect expected it (it then gets sparks).</summary>
        internal static bool TakeDrop(Vector2 pos)
        {
            float now = Time.realtimeSinceStartup;
            Drops.RemoveAll(d => now > d.At + 5f); // late or never came (casprep fx)
            for (int i = 0; i < Drops.Count; i++)
            {
                if (now < Drops[i].At - 1.5f || Vector2.Distance(Drops[i].Pos, pos) > DropMatchDistance) continue;
                Drops.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>Lightning crawling over a freshly delivered crate for a few seconds.</summary>
        internal static void AttachCrateSparks(Transform crate)
        {
            try
            {
                var go = Utils.Create("Special/TeslaMini", crate);
                if (go == null) return;
                go.transform.localPosition = Vector3.zero;
                go.transform.rotation = Quaternion.identity;
                UnityEngine.Object.Destroy(go, CrateSparkSeconds);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Crate sparks unavailable: " + e.Message);
            }
        }

        public const float CrateSparkSeconds = 3f;

        /// <param name="text">Voice line, or null when another player called the crate.</param>
        /// <param name="color">The caller's colour for the glow (multiplayer), or null for the default.</param>
        private static void Play(Vector2 pos, string text, float delay, Color? color)
        {
            ExpectDrop(pos, Mathf.Max(LeadSeconds, delay));
            try
            {
                var go = new GameObject("CasPrepDelivery");
                go.transform.position = pos;
                go.AddComponent<DeliveryFx>().Setup(text, Mathf.Max(LeadSeconds, delay), color);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Delivery effect failed: " + e.Message);
            }
        }

        private static AudioClip _clip;
        private static bool _clipTried;

        /// <summary>Teleport sound ("Strange Teleport Sound" by GaryQ, freesound.org, CC0), embedded as 16-bit PCM WAV.</summary>
        internal static AudioClip Clip
        {
            get
            {
                if (_clipTried) return _clip;
                _clipTried = true;
                try
                {
                    using (var stream = typeof(Delivery).Assembly.GetManifestResourceStream("CasPrepared.sound.delivery.wav"))
                    {
                        if (stream == null) throw new Exception("resource not found");
                        using (var ms = new MemoryStream())
                        {
                            stream.CopyTo(ms);
                            _clip = DecodeWav(ms.ToArray(), "casprep_delivery");
                        }
                    }
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning("Delivery sound unavailable: " + e.Message);
                }
                return _clip;
            }
        }

        /// <summary>Minimal RIFF reader: 16-bit PCM, any channel count and rate.</summary>
        private static AudioClip DecodeWav(byte[] d, string name)
        {
            int channels = 0, rate = 0, bits = 0, dataStart = -1, dataLength = 0;
            int i = 12;
            while (i + 8 <= d.Length)
            {
                int size = BitConverter.ToInt32(d, i + 4);
                string id = System.Text.Encoding.ASCII.GetString(d, i, 4);
                if (id == "fmt ")
                {
                    if (BitConverter.ToInt16(d, i + 8) != 1) throw new Exception("not PCM");
                    channels = BitConverter.ToInt16(d, i + 10);
                    rate = BitConverter.ToInt32(d, i + 12);
                    bits = BitConverter.ToInt16(d, i + 22);
                }
                else if (id == "data")
                {
                    dataStart = i + 8;
                    dataLength = Math.Min(size, d.Length - dataStart);
                    break;
                }
                i += 8 + size + (size & 1);
            }
            if (bits != 16 || channels <= 0 || rate <= 0 || dataStart < 0) throw new Exception("unsupported WAV");

            int count = dataLength / 2;
            var samples = new float[count];
            for (int s = 0; s < count; s++) samples[s] = BitConverter.ToInt16(d, dataStart + s * 2) / 32768f;
            var clip = AudioClip.Create(name, count / channels, channels, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }

    /// <summary>Plays one delivery at its GameObject's position, then removes itself.</summary>
    internal sealed class DeliveryFx : MonoBehaviour
    {
        private static readonly Color FlashColor = new Color(0.75f, 0.9f, 1f);
        private const float LoudnessDistance = 2f;
        private const float FlashIntensity = 30f; // halved after community feedback (too bright)
        private const float FlashRadius = 18f;
        private const float FlashEndRadius = 6f;
        private const float FlashFade = 1.6f;
        private const float DistortMax = 0.09f;
        // the crystal's distortion sprite covers the whole screen at scale 1: keep it to a small area
        private const float DistortStartScale = 0.5f;
        private const float DistortEndScale = 0.12f;

        private static readonly System.Reflection.FieldInfo TalkerText = typeof(Talker).GetField("text");

        private string _text;
        private float _delay;     // from now to the crate
        private float _soundAt;    // sound, sparks and distortion start
        private float _time;
        private bool _talked, _soundStarted, _flashed;

        private Talker _talker;
        private GameObject _sparks, _distort, _dark;
        private SpriteRenderer _darkRenderer, _darkRenderer2;
        private bool _marked;
        private Material _distortMat;
        private Light2D _light;

        private Color _lightColor = FlashColor;

        public void Setup(string text, float delay, Color? color)
        {
            _text = text;
            _delay = delay;
            _soundAt = Mathf.Max(0f, delay - Delivery.LeadSeconds);
            // the light takes the caller's colour, a bit towards white so the flash stays a flash
            if (color.HasValue) _lightColor = Color.Lerp(color.Value, Color.white, 0.25f);
            if (!string.IsNullOrEmpty(text)) _talker = CreateTalker();
        }

        /// <summary>The watch's own Talker settings: its text prefab and its voice.</summary>
        private Talker CreateTalker()
        {
            try
            {
                var source = Resources.Load<GameObject>("watch")?.GetComponent<Talker>();
                if (source == null || source.textPrefab == null) return null;
                var talker = gameObject.AddComponent<Talker>();
                talker.textPrefab = source.textPrefab;
                talker.talkSoundCustom = source.talkSoundCustom;
                talker.isSoundGlobal = false;
                return talker;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Delivery voice unavailable: " + e.Message);
                return null;
            }
        }

        private void Update()
        {
            _time += Mathf.Min(Time.unscaledDeltaTime, 0.2f);

            // Talker.Start clears the line, and Unity may run it after this Update (when the effect was created
            // from the UI): wait until Start has created the talker's text object.
            if (!_talked && (_talker == null || TalkerText?.GetValue(_talker) != null))
            {
                _talked = true;
                if (_talker != null && !string.IsNullOrEmpty(_text)) _talker.Talk(_text);
            }

            if (!_soundStarted && _time >= _soundAt) StartTeleport();
            if (_soundStarted) Animate(_time - _soundAt);

            float talkEnd = _text != null ? _text.Length / 18f + 3f : 0f;
            if (_time >= Mathf.Max(_soundAt + Delivery.SoundSeconds, talkEnd) + 0.2f) Destroy(gameObject);
        }

        private void StartTeleport()
        {
            _soundStarted = true;
            var clip = Delivery.Clip;
            if (clip != null)
            {
                var source = Sound.Play(clip, transform.position, twoDimensional: false, pitchShift: false);
                // volume is already 1 (the cap) and the samples peak at ~0.8: twice the full-volume distance
                // makes it about twice as loud near the drop point without clipping
                if (source != null) source.minDistance *= LoudnessDistance;
            }

            _sparks = Spawn("Special/Tesla");
            _distort = Spawn("Special/CrystalDistort");
            if (_distort != null)
            {
                var r = _distort.GetComponent<SpriteRenderer>();
                if (r != null) _distortMat = r.material;
            }
            _dark = CreateDarkness();
            _light = CrateGlow.Attach(transform);
            if (_light != null)
            {
                _light.color = _lightColor;
                _light.intensity = 0f;
            }
        }

        private GameObject Spawn(string prefab)
        {
            try
            {
                var go = Utils.Create(prefab, transform);
                if (go == null) return null;
                go.transform.localPosition = Vector3.zero;
                go.transform.rotation = Quaternion.identity;
                return go;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Delivery effect '{prefab}' unavailable: {e.Message}");
                return null;
            }
        }

        /// <param name="t">Seconds since the sound started.</param>
        private void Animate(float t)
        {
            float lead = Delivery.LeadSeconds;

            // distortion: the area contracts towards the drop point, strongest right before the crate
            if (_distort != null)
            {
                if (t < lead)
                {
                    float k = t / lead;
                    _distort.transform.localScale = Vector3.one * Mathf.Lerp(DistortStartScale, DistortEndScale, k * k);
                    _distortMat?.SetFloat("_DistortStrength", DistortMax * Mathf.SmoothStep(0f, 1f, k));
                }
                else
                {
                    Destroy(_distort);
                    _distort = null;
                }
            }

            // sparks: grow while charging, fade in size after the crate, gone when the sound ends
            if (_sparks != null)
            {
                float size = t < lead ? Mathf.Lerp(0.6f, 1.4f, t / lead)
                    : Mathf.Lerp(1.4f, 0.3f, Mathf.Clamp01((t - lead) / (Delivery.SoundSeconds - lead)));
                _sparks.transform.localScale = Vector3.one * size;
                if (t >= Delivery.SoundSeconds)
                {
                    Destroy(_sparks);
                    _sparks = null;
                }
            }

            // darkness: a dark spot spreads from the drop point until the peak and vanishes as the light bursts out of it
            if (_dark != null)
            {
                if (t < lead)
                {
                    float k = t / lead;
                    _dark.transform.localScale = Vector3.one * Mathf.Lerp(DarkStartSize, DarkEndSize, Mathf.SmoothStep(0f, 1f, k));
                    SetDarkAlpha(DarkMax * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k * 1.6f)));
                }
                else
                {
                    float k = Mathf.Clamp01((t - lead) / DarkVanish);
                    SetDarkAlpha(DarkMax * (1f - k));
                    if (k >= 1f)
                    {
                        Destroy(_dark);
                        _dark = null;
                    }
                }
            }

            // scorch mark where the crate landed, like an explosion's (stays with the chunk)
            if (!_marked && t >= lead)
            {
                _marked = true;
                PlaceMark();
                // a burst of lightning as the crate appears
                var burst = Spawn("Special/Tesla");
                if (burst != null)
                {
                    burst.transform.localScale = Vector3.one * BurstScale;
                    Destroy(burst, BurstSeconds);
                }
            }

            // light: faint glow while charging, a bright flash when the crate appears, then fades out
            if (_light != null)
            {
                if (t < lead)
                {
                    float k = t / lead;
                    _light.intensity = 0.4f + 1.2f * k * k + 0.25f * Mathf.PerlinNoise(t * 12f, 0.5f);
                    _light.pointLightOuterRadius = Mathf.Lerp(1.5f, 3.5f, k);
                }
                else
                {
                    if (!_flashed)
                    {
                        _flashed = true;
                        _light.pointLightOuterRadius = FlashRadius;
                    }
                    float k = Mathf.Clamp01((t - lead) / FlashFade);
                    _light.intensity = FlashIntensity * (1f - k) * (1f - k);
                    _light.pointLightOuterRadius = Mathf.Lerp(FlashRadius, FlashEndRadius, k);
                }
            }
        }

        // ---- darkness ----

        private const float DarkStartSize = 1.5f; // diameter in world units when the sound starts
        private const float DarkEndSize = 8f;     // diameter at the peak, right before the crate
        private const float DarkMax = 1f;         // two stacked copies: the soft edge gets dark too
        private const float DarkVanish = 0.15f;   // gone this fast once the light bursts
        private const float MarkScale = 0.7f;
        private const float BurstScale = 2.2f;
        private const float BurstSeconds = 1f;

        private static Sprite _darkSprite;
        private static bool _darkLogged;

        /// <summary>images/dark.png (64x64, black with soft alpha); 64 px per unit, so one world unit across at scale 1.</summary>
        private static Sprite DarkSprite
        {
            get
            {
                if (_darkSprite == null) _darkSprite = AssetLoader.LoadEmbeddedSprite("images.dark.png", 64f, typeof(Delivery).Assembly);
                return _darkSprite;
            }
        }

        private GameObject CreateDarkness()
        {
            try
            {
                var go = new GameObject("CasPrepDarkness");
                go.transform.SetParent(transform, false);
                _darkRenderer = go.AddComponent<SpriteRenderer>();
                _darkRenderer.sprite = DarkSprite;
                _darkRenderer.color = new Color(1f, 1f, 1f, 0f);
                // right above the distortion: it samples the screen drawn before it, so anything under it
                // (like this spot was at first) gets painted over
                var distort = _distort != null ? _distort.GetComponent<SpriteRenderer>() : null;
                if (distort != null)
                {
                    _darkRenderer.sortingLayerID = distort.sortingLayerID;
                    _darkRenderer.sortingOrder = distort.sortingOrder + 1;
                }
                if (!_darkLogged)
                {
                    _darkLogged = true;
                    Plugin.Logger.LogInfo($"Delivery darkness: sprite={(DarkSprite != null)}, layer={SortingLayer.IDToName(_darkRenderer.sortingLayerID)}, " +
                                          $"order={_darkRenderer.sortingOrder}, material={_darkRenderer.sharedMaterial?.name ?? "none"}");
                }
                // a second copy on top darkens the soft edge (alpha 1-(1-a)^2) without a bigger sprite
                var second = new GameObject("CasPrepDarkness2");
                second.transform.SetParent(go.transform, false);
                _darkRenderer2 = second.AddComponent<SpriteRenderer>();
                _darkRenderer2.sprite = _darkRenderer.sprite;
                _darkRenderer2.color = _darkRenderer.color;
                _darkRenderer2.sortingLayerID = _darkRenderer.sortingLayerID;
                _darkRenderer2.sortingOrder = _darkRenderer.sortingOrder + 1;
                go.transform.localScale = Vector3.one * DarkStartSize;
                return go;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Delivery darkness unavailable: " + e.Message);
                return null;
            }
        }

        private void SetDarkAlpha(float a)
        {
            var c = new Color(1f, 1f, 1f, a);
            if (_darkRenderer != null) _darkRenderer.color = c;
            if (_darkRenderer2 != null) _darkRenderer2.color = c;
        }

        /// <summary>The game's explosion scorch mark, parented to the chunk the way explosions do it.</summary>
        private void PlaceMark()
        {
            try
            {
                var world = WorldGeneration.world;
                if (world == null) return;
                var chunk = world.GetClosestChunk(world.WorldToBlockPos(transform.position));
                if (chunk == null) return;
                var mark = Instantiate(Resources.Load("Special/blastmark"), chunk.transform) as GameObject;
                if (mark == null) return;
                mark.transform.position = transform.position;
                mark.transform.eulerAngles = new Vector3(0f, 0f, UnityEngine.Random.value * 360f);
                mark.transform.localScale *= MarkScale;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Delivery scorch mark unavailable: " + e.Message);
            }
        }

        private void OnDestroy()
        {
            // the Talker's text object lives outside this GameObject
            // (read by reflection: the field's TextMeshPro type is not referenced by this project)
            if (_talker != null && TalkerText?.GetValue(_talker) is Component text && text != null) Destroy(text.gameObject);
        }
    }
}
