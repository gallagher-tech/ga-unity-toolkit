using System.Collections.Generic;
using System.Linq;
using DistantLands.Cozy.Data;
using GAToolkit.Weather.Cozy;
using UnityEngine;

using GAToolkit.Examples.DesignerKit;

namespace GAToolkit.Examples.CozyDesigner
{
    /// <summary>
    /// Everything the designer edits, as Play-mode copies of the real assets.
    ///
    /// Editing a ScriptableObject asset in Play mode writes straight to the file, and COZY's own
    /// profiles live inside its package. So the designer never touches the originals: it edits
    /// copies, shows the copies on screen, and only writes back when Save is pressed
    /// (see DesignerSaving).
    /// </summary>
    public class WorkingSet
    {
        public class StateEntry
        {
            /// <summary>The asset this came from (null for a state made in the designer and not saved yet).</summary>
            public CozyWeatherState Source;
            /// <summary>The copy shown and edited.</summary>
            public CozyWeatherState Work;
            public bool Dirty;
        }

        public readonly List<StateEntry> States = new List<StateEntry>();

        // Weather profiles: work copy <-> the asset it came from (or was last saved to).
        private readonly Dictionary<WeatherProfile, WeatherProfile> workBySource = new Dictionary<WeatherProfile, WeatherProfile>();
        private readonly Dictionary<WeatherProfile, WeatherProfile> sourceByWork = new Dictionary<WeatherProfile, WeatherProfile>();

        /// <summary>FX copy -> the FX asset it came from. FX not in here were not copied (e.g. Multi FX).</summary>
        public readonly Dictionary<FXProfile, FXProfile> FxSource = new Dictionary<FXProfile, FXProfile>();

        public readonly HashSet<WeatherProfile> DirtyProfiles = new HashSet<WeatherProfile>();
        public readonly HashSet<FXProfile> DirtyFx = new HashSet<FXProfile>();

        public AtmosphereProfile AtmosphereSource, AtmosphereWork;
        public CozySceneLook LookSource, LookWork;
        public bool LookDirty;

        #region States

        public StateEntry Find(CozyWeatherState work) => States.FirstOrDefault(e => e.Work == work);
        public StateEntry FindBySource(CozyWeatherState source) => States.FirstOrDefault(e => e.Source == source);

        /// <summary>Adds a state asset, copying it and the weather profiles it uses.</summary>
        public StateEntry Add(CozyWeatherState source)
        {
            if (source == null) return null;
            var existing = FindBySource(source);
            if (existing != null) return existing;

            var work = Object.Instantiate(source);
            work.name = source.name;
            foreach (var p in work.cozyProfiles)
                if (p != null && p.profile != null) p.profile = WorkProfile(p.profile);

            var entry = new StateEntry { Source = source, Work = work };
            States.Add(entry);
            return entry;
        }

        public StateEntry CreateNew(string name)
        {
            var work = ScriptableObject.CreateInstance<CozyWeatherState>();
            work.name = UniqueName(name);
            var entry = new StateEntry { Work = work, Dirty = true };
            States.Add(entry);
            return entry;
        }

        /// <summary>Copies a state, with its own copies of its profiles so the two can differ.</summary>
        public StateEntry Duplicate(StateEntry original)
        {
            var work = Object.Instantiate(original.Work);
            work.name = UniqueName(original.Work.name + " Copy");
            foreach (var p in work.cozyProfiles)
                if (p != null && p.profile != null) p.profile = CloneProfile(p.profile, p.profile.name + " Copy");
            var entry = new StateEntry { Work = work, Dirty = true };
            States.Add(entry);
            return entry;
        }

        public string UniqueName(string name)
        {
            string result = name;
            for (int i = 2; States.Any(e => e.Work.name == result); i++)
                result = $"{name} {i}";
            return result;
        }

        /// <summary>A state needs saving if it, or any profile or FX it uses, changed.</summary>
        public bool IsDirty(StateEntry entry)
        {
            if (entry.Dirty) return true;
            foreach (var p in entry.Work.cozyProfiles)
                if (p?.profile != null && DirtyProfiles.Contains(p.profile)) return true;
            return false;
        }

        /// <summary>Other states that use the same working profile.</summary>
        public List<StateEntry> UsersOf(WeatherProfile work, StateEntry except = null) =>
            States.Where(e => e != except && e.Work.cozyProfiles.Any(p => p != null && p.profile == work)).ToList();

        #endregion

        #region Profiles

        public WeatherProfile SourceOf(WeatherProfile work) => work != null && sourceByWork.TryGetValue(work, out var s) ? s : null;

        public bool IsWorkCopy(WeatherProfile profile) => profile != null && sourceByWork.ContainsKey(profile);

        /// <summary>The working copy for a profile asset, made on first use.</summary>
        public WeatherProfile WorkProfile(WeatherProfile source)
        {
            if (source == null) return null;
            if (IsWorkCopy(source)) return source;
            if (workBySource.TryGetValue(source, out var work)) return work;

            work = CopyProfile(source, source.name);
            SetSource(work, source);
            return work;
        }

        /// <summary>A new, independent copy (saved as a new asset).</summary>
        public WeatherProfile CloneProfile(WeatherProfile work, string name)
        {
            var copy = CopyProfile(work, name);
            sourceByWork[copy] = null;
            DirtyProfiles.Add(copy);
            return copy;
        }

        /// <summary>Records which asset a working profile saves to.</summary>
        public void SetSource(WeatherProfile work, WeatherProfile source)
        {
            var old = SourceOf(work);
            if (old != null && workBySource.TryGetValue(old, out var w) && w == work)
                workBySource.Remove(old);
            sourceByWork[work] = source;
            if (source != null) workBySource[source] = work;
        }

        private WeatherProfile CopyProfile(WeatherProfile original, string name)
        {
            var copy = Object.Instantiate(original);
            copy.name = name;
            if (original.FX != null)
            {
                copy.FX = new FXProfile[original.FX.Length];
                for (int i = 0; i < original.FX.Length; i++)
                {
                    var fx = original.FX[i];
                    // Multi FX hold other FX by reference; leave them shared for now.
                    if (fx == null || fx is MultiFXProfile) { copy.FX[i] = fx; continue; }
                    var fxCopy = Object.Instantiate(fx);
                    fxCopy.name = fx.name;
                    // A copy of a copy still traces back to the original asset.
                    FxSource[fxCopy] = FxSource.TryGetValue(fx, out var fxSource) ? fxSource : fx;
                    if (DirtyFx.Contains(fx)) DirtyFx.Add(fxCopy); // carries unsaved edits
                    copy.FX[i] = fxCopy;
                }
            }
            return copy;
        }

        public void MarkFxDirty(WeatherProfile profile, FXProfile fx)
        {
            DirtyFx.Add(fx);
            DirtyProfiles.Add(profile);
        }

        #endregion
    }
}
