using System;
using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Multiplayer
{
    /// A landscape an add-on mod gives the game: the height and the ground colour at any point. Pure functions of the
    /// position (and the add-on's own world seed): TLD Revamp calls them from worker threads, and every player in a
    /// session must get exactly the same numbers.
    public sealed class TerrainSource
    {
        /// A short id (letters, digits, '-', '_', '.') and the name the new-game Terrain dropdown shows.
        public string Id, Name;

        /// The ground's height (m) at global x/z, before roads and buildings blend it: what terrain tiles, scenery and
        /// the distant terrain stand on. Required.
        public Func<double, double, double> Ground;

        /// The height the road generator and building placement read (the game's Height(position) with no road list).
        /// Lets the ground drop away under a road (a canyon under a bridge) while the road keeps its own line. Null:
        /// the ground.
        public Func<double, double, double> Road;

        /// How strongly the ground is pulled to a road's height near the road at x/z, 0..1 (0: not at all, as under a
        /// bridge span). Null: always 1, as in the game.
        public Func<double, double, double> RoadBlend;

        /// The ground's vertex colour at x/z for a height, as the game's TerrainBiome shader reads it (r desert sand,
        /// g grass, b snow, a dirt). Required.
        public Func<double, double, double, Color> Colour;

        /// The game's biome number for a colour (0 desert, 1 snow, 2 grass), with and without snow: the game's roads,
        /// buildings, weather and footsteps read it. Null: the game's own rule.
        public Func<Color, int> BiomeNumber, BiomeNumberNoSnow;

        /// Set by TLD Revamp's new-game Terrain dropdown: the player picked this landscape for the next new game.
        public bool ChosenForNewGame { get; internal set; }

        /// The road layout TLD Revamp uses under this landscape: true = the main road only, false = the game's
        /// crossroads.
        public bool MainRoadOnly = true;

        /// Optional (API 10): can the road between two of the road generator's dots (global x/z of the link's first
        /// and second dot) be laid now without a long stall on this landscape's side? TLD Revamp asks on the main
        /// thread before it makes a road nobody needs this very frame (the roads a building or a distant terrain tile is
        /// fitted to); false means: start getting ready in the background, TLD Revamp asks again in a later frame. The
        /// road is then made exactly as it would have been: only the frame it is made in changes, so the answer must not
        /// change any number the landscape gives. Called on the main thread; null (or a TLD Revamp before API 10): every
        /// road is made at once, as before.
        public Func<double, double, double, double, bool> LinkReady;

        /// Optional (API 11): the course of the road between two of the road generator's dots (global x/z of the link's
        /// first and second dot) where this landscape lays it itself: x, z pairs every ~10 m from the first dot to the
        /// second, or null where the road follows the game's own course. The road atlas (RoadAtlas) gives it to maps
        /// and signs. Called on a background thread, one link at a time; the answer must depend on the world's seed and
        /// settings alone.
        public Func<double, double, double, double, double[]> LinkCourse;

        /// Optional (API 11): the choices the running world was made with that change its land (at most 512 characters, the
        /// add-on's own format). A joiner gets them with the landscape's id, before the host's world loads there
        /// (TerrainApi.HostOptions), and must make the land from them instead of its own settings.
        public Func<string> WorldOptions;

        /// Optional (API 10): the add-on's BepInEx plugin GUID. While its landscape is picked on the new-game screen, a
        /// gear beside the Terrain row opens that plugin's settings, so choices for a new world can be made there.
        public string SettingsPlugin;
    }

    /// Landscapes from add-on mods (TerrainSource). Register at startup; the new-game Terrain dropdown then offers it.
    /// The add-on decides which world uses it: call Use before the map starts generating (a prefix on
    /// mapSettingScript.FStart with HarmonyPriority.First, so it runs before TLD Revamp's), with the source for a new
    /// game picked on the dropdown (ChosenForNewGame), a loaded save of such a world, or a host's world of it
    /// (HostSource, which comes first); Use(null) otherwise. TLD Revamp then routes the game's terrain to it for that world.
    public static class TerrainApi
    {
        static readonly List<TerrainSource> _sources = new List<TerrainSource>();

        public static IReadOnlyList<TerrainSource> Sources => _sources;

        /// The landscape of the world that starts next (or runs now); null = the game's own (or a TLD Revamp mode).
        public static TerrainSource Current { get; private set; }

        public static void Register(TerrainSource source)
        {
            if (source == null || source.Ground == null || source.Colour == null)
                throw new ArgumentException("a terrain source needs at least Ground and Colour");
            if (!ValidId(source.Id)) throw new ArgumentException("terrain id must be 1-64 letters, digits, '-', '_' or '.': " + source.Id);
            foreach (var s in _sources) if (s.Id == source.Id) throw new ArgumentException("terrain already registered: " + source.Id);
            if (string.IsNullOrEmpty(source.Name)) source.Name = source.Id;
            _sources.Add(source);
        }

        public static void Use(TerrainSource source)
        {
            if (source != null && !_sources.Contains(source)) throw new ArgumentException("register the terrain source first");
            Current = source;
        }

        /// Joining someone: the landscape of the host's world, from the join handshake, set before the host's world
        /// starts loading here (the session's mod settings only come once it stands). Its source's Id; "" = the game's
        /// own terrain or a TLD Revamp mode; null = not joining anyone, or a host that sends none (an older TLD Revamp).
        public static string HostSource { get; private set; }

        /// With HostSource (API 11): what the host's landscape says its world was made with (TerrainSource.WorldOptions).
        /// Null: it says nothing, or an older TLD Revamp. It comes from another machine: read it with care.
        public static string HostOptions { get; private set; }

        internal const int MaxOptions = 512;

        /// The host's side: the options of the landscape in use, null for none.
        internal static string CurrentOptions()
        {
            var get = Current?.WorldOptions;
            if (get == null) return null;
            string o = get();
            if (o != null && o.Length > MaxOptions) throw new ArgumentException("a landscape's world options are longer than " + MaxOptions + " characters");
            return o;
        }

        internal static void TakeHost(string id, string options = null)
        {
            HostSource = id;
            HostOptions = options != null && options.Length <= MaxOptions ? options : null;
        }
        internal static void ClearHost() { HostSource = null; HostOptions = null; }

        /// TLD Revamp's dropdown: which source (if any) is picked for the next new game.
        public static void Choose(TerrainSource source)
        {
            foreach (var s in _sources) s.ChosenForNewGame = ReferenceEquals(s, source);
        }

        static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char c in id) if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) return false;
            return true;
        }
    }
}
