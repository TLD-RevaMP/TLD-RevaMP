using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TLDRevamp.Cinematic
{
    /// How the cinematic camera renders: each of the rig's cameras renders like the game's camera it mirrors.
    ///
    /// The rig's cameras were bare Camera components: the stills lacked what the game's cameras carry (found taking
    /// catalog shots, 2026-12-15). The gameplay camera and the distant camera each have a PostProcessLayer (colour
    /// grading, ambient occlusion, bloom, the game's anti-aliasing) and render a depth and motion-vector texture for it;
    /// the sky camera has the game's makeskystuffvisible (it brings the sun, moon and clouds to the camera for its pass)
    /// and disablefogoncamera (no fog on the sky dome); the gameplay camera's camscript turns fog off with distant
    /// terrain on. A rig camera now gets its own PostProcessLayer with the game layer's settings, the flare layer,
    /// the sky camera's two components (the game's own classes, which touch nothing but the sky objects for the pass
    /// and the fog flag), and the gameplay camera's fog rule.
    ///
    /// The game's cameras are only read. Their camscript is not copied: it runs the game's own per-frame PreRender and
    /// the car mirrors for its camera. The post-processing types are found by name, as elsewhere in RevaMP: the
    /// assembly is not referenced.
    internal static class CinematicRendering
    {
        private const string LayerType = "UnityEngine.Rendering.PostProcessing.PostProcessLayer";

        /// Renders `rig` like `game`. sky: the game's sky camera (its two sky components); fogRule: apply the game
        /// camera's camscript fog rule before the rig camera renders. Cheap after the first call (called every frame).
        /// Off: the rig's cameras as bare as they were (for an A/B: tools/cinelook.py). Takes effect on a rig built after it.
        public static bool Enabled = true;

        public static void Match(Camera game, Camera rig, bool sky)
        {
            if (!Enabled || game == null || rig == null) return;
            rig.allowHDR = game.allowHDR;
            rig.allowMSAA = game.allowMSAA;
            rig.renderingPath = game.renderingPath;
            rig.depthTextureMode = game.depthTextureMode;
            rig.useOcclusionCulling = game.useOcclusionCulling;
            rig.layerCullSpherical = game.layerCullSpherical;
            var cull = game.layerCullDistances;
            if (!Same(cull, rig.layerCullDistances)) rig.layerCullDistances = cull;
            MatchFlare(game, rig);
            MatchPostProcess(game, rig);
            if (sky)
            {
                Ensure<makeskystuffvisible>(rig, game.GetComponent<makeskystuffvisible>());
                Ensure<disablefogoncamera>(rig, game.GetComponent<disablefogoncamera>());
            }
            if (!sky && game.GetComponent<camscript>() is camscript main && main.isMain) OwnHead(game, rig);
            var fog = rig.GetComponent<FogRule>();
            var src = game.GetComponent<camscript>();
            if (src != null && src.fogDisableWithDistantTerrain)
            {
                if (fog == null) fog = rig.gameObject.AddComponent<FogRule>();
                fog.Layer = Layer(rig);
                if (!fog.enabled) fog.enabled = true;
            }
            else if (fog != null && fog.enabled) fog.enabled = false;
        }

        private static bool Same(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return a == b;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// The game component on the rig camera as on the game's, on or off with it (the game's own class).
        private static void Ensure<T>(Camera rig, T game) where T : Behaviour
        {
            var have = rig.GetComponent<T>();
            if (game == null) { if (have != null && have.enabled) have.enabled = false; return; }
            if (have == null) have = rig.gameObject.AddComponent<T>();
            if (have.enabled != game.isActiveAndEnabled) have.enabled = game.isActiveAndEnabled;
        }

        private static void MatchFlare(Camera game, Camera rig)
        {
            var src = game.GetComponent<FlareLayer>();
            var have = rig.GetComponent<FlareLayer>();
            bool on = src != null && src.enabled;
            if (on && have == null) have = rig.gameObject.AddComponent<FlareLayer>();
            if (have != null && have.enabled != on) have.enabled = on;
        }

        // ---- the post-processing layer

        private static Behaviour Layer(Component c)
        {
            foreach (var b in c.GetComponents<Behaviour>())
                if (b != null && b.GetType().FullName == LayerType) return b;
            return null;
        }

        /// The fields copied once, at creation: the layer's serialized settings. Runtime state (history buffers, the
        /// render contexts) is not serialized, so it isn't copied: each camera keeps its own.
        private static List<FieldInfo> _serialized;
        private static FieldInfo _trigger, _resources, _aaMode, _volumeLayer, _fog, _fogEnabled;
        private static MethodInfo _init;

        private static void Fields(Type t)
        {
            if (_serialized != null) return;
            _serialized = new List<FieldInfo>();
            for (var type = t; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!f.IsNotSerialized && (f.IsPublic || f.IsDefined(typeof(SerializeField), false))) _serialized.Add(f);
            const BindingFlags pub = BindingFlags.Public | BindingFlags.Instance;
            _trigger = GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:volumeTrigger", t, pub);
            _resources = GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:m_Resources", t, BindingFlags.NonPublic | BindingFlags.Instance);
            _aaMode = GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:antialiasingMode", t, pub);
            _volumeLayer = GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:volumeLayer", t, pub);
            _fog = GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:fog", t, pub);
            _fogEnabled = _fog == null ? null : GameLookups.NamedField(typeof(Component), "UnityEngine.Rendering.PostProcessing.Fog:enabled", _fog.FieldType, pub);
            _init = GameLookups.NamedMethod(typeof(Component), "UnityEngine.Rendering.PostProcessing.PostProcessLayer:Init", t, pub);
        }

        private static void MatchPostProcess(Camera game, Camera rig)
        {
            var src = Layer(game);
            var have = Layer(rig);
            if (src == null)
            {
                if (have != null && have.enabled) have.enabled = false;
                return;
            }
            var t = src.GetType();
            Fields(t);
            if (have == null)
            {
                // Added on an inactive object, so its OnEnable runs once everything is in place (it initialises with
                // the resources it has then)
                var go = rig.gameObject;
                bool active = go.activeSelf;
                go.SetActive(false);
                try
                {
                    have = (Behaviour)go.AddComponent(t);
                    foreach (var f in _serialized)
                    {
                        object v = f.GetValue(src);
                        if (v == null || f.FieldType.IsValueType || v is string || v is UnityEngine.Object) { f.SetValue(have, v); continue; }
                        // a settings object (the anti-aliasing, fog, dithering, debug settings): a copy of its own,
                        // never the game layer's object (the temporal anti-aliasing keeps per-camera history in it)
                        object mine = f.GetValue(have) ?? Activator.CreateInstance(f.FieldType);
                        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(v), mine);
                        f.SetValue(have, mine);
                    }
                    _trigger?.SetValue(have, rig.transform);   // volumes blend by where the rig camera is
                    if (_init != null && _resources != null) _init.Invoke(have, new[] { _resources.GetValue(src) });
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("cinematic camera: post-processing not copied: " + e.Message);
                    if (have != null) UnityEngine.Object.Destroy(have);
                    have = null;
                }
                finally { go.SetActive(active); }
                if (have == null) return;
            }
            // what the game changes while playing: the anti-aliasing choice, the volume layer, the fog switch
            if (_aaMode != null) { var m = _aaMode.GetValue(src); if (!Equals(m, _aaMode.GetValue(have))) _aaMode.SetValue(have, m); }
            if (_volumeLayer != null) _volumeLayer.SetValue(have, _volumeLayer.GetValue(src));
            if (_fog != null && _fogEnabled != null)
            {
                object a = _fog.GetValue(src), b = _fog.GetValue(have);
                if (a != null && b != null) _fogEnabled.SetValue(b, _fogEnabled.GetValue(a));
            }
            if (have.enabled != src.enabled) have.enabled = src.enabled;
        }

        /// Within this distance of the player's eye the cinematic camera sees the player's own head from inside (thin
        /// strokes of hair and head across the view, from the start pose, which is the eye): it hides what the player
        /// camera hides for its own pass (makeinvisible), and only then. Further away the player is filmed whole.
        public static float OwnHeadHideM = 0.5f;

        private static void OwnHead(Camera game, Camera rig)
        {
            var hide = game.GetComponent<makeinvisible>();
            var clip = game.GetComponent<setsubshaderplayercamscript>();
            var have = rig.GetComponent<HideOwnHead>();
            if ((hide == null && clip == null) || OwnHeadHideM <= 0f) { if (have != null && have.enabled) have.enabled = false; return; }
            if (have == null) have = rig.gameObject.AddComponent<HideOwnHead>();
            have.Source = hide; have.Clip = clip; have.Eye = game.transform;
            if (!have.enabled) have.enabled = true;
        }

        /// The player camera's own two steps around the rig camera's pass, while the rig camera is at the eye, exactly as
        /// the game does them around every player-camera pass: makeinvisible's renderers off and on, and the player
        /// model's near clip (setsubshaderplayercamscript: the outfit materials' _Dist set for the pass and reset to 0
        /// after; the thin strokes were the head and hair inside that distance).
        internal sealed class HideOwnHead : MonoBehaviour
        {
            public makeinvisible Source;
            public setsubshaderplayercamscript Clip;
            public Transform Eye;
            private bool _hidden;
            private void OnPreRender()
            {
                _hidden = Eye != null && (transform.position - Eye.position).sqrMagnitude < OwnHeadHideM * OwnHeadHideM;
                if (!_hidden) return;
                if (Source != null) Source.PreRender();
                if (Clip != null) foreach (var outfit in Clip.script) if (outfit != null) outfit.SetDistance();
            }
            private void OnPostRender()
            {
                if (!_hidden) return;
                _hidden = false;
                if (Source != null) Source.PostRender();
                if (Clip != null) foreach (var outfit in Clip.script) if (outfit != null) outfit.ReSetDistance();
            }
        }

        /// The gameplay camera's fog rule (camscript.fogDisableWithDistantTerrain), for the rig camera's own pass: no
        /// fog in the near view while distant terrain is on, the player's fog setting otherwise.
        internal sealed class FogRule : MonoBehaviour
        {
            public Behaviour Layer;
            private void OnPreRender()
            {
                var s = settingsscript.s != null ? settingsscript.s.S : null;
                if (s == null) return;
                bool fog = !s.GetDistantTerrain() && s.BFog;
                RenderSettings.fog = fog;
                if (Layer != null && _fog != null && _fogEnabled != null)
                {
                    var f = _fog.GetValue(Layer);
                    if (f != null) _fogEnabled.SetValue(f, fog);
                }
            }
        }
    }
}
