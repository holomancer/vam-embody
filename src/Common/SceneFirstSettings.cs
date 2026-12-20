using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleJSON;
using UnityEngine;

// Settings marked ** in the UI: the scene's value when the scene sets one, otherwise the player's, from their profile.
// A scene only saves the values it set, so the player's own values never end up in it.
public class SceneFirstSettings
{
    // Lists the settings the scene set, so a scene can also keep a default value on purpose.
    // In older files, which have no list, any non-default value counts as set.
    private const string SceneSetKey = "SceneSet";

    private abstract class Entry
    {
        public string key;
        public bool setByScene;
        public abstract bool IsDefaultLive();
        public abstract bool HoldsNonDefault(JSONClass jc);
        public abstract void ReadPlayer(JSONClass jc);
        public abstract void ReadLive(JSONClass jc);
        public abstract void WriteLive(JSONClass jc);
        public abstract void ApplyPlayer();
        public abstract void ResetPlayer();
        // Takes a changed live value as the player's. Returns whether it changed.
        public abstract bool CaptureIfChanged();
        public abstract bool DiffersFromLoaded();
        // Reads the value back after loading, since linked settings may have adjusted it.
        public abstract void SyncApplied();
        public bool loadedSetByScene;
    }

    private class Entry<T> : Entry
    {
        public Func<T> get;
        public Action<T> set;
        public T defaultVal;
        public Func<JSONNode, T> read;
        public Action<JSONClass, string, T> write;
        public Func<T, T, bool> equals;
        public T player;
        public T applied;
        public T loaded;

        public override bool IsDefaultLive() => equals(get(), defaultVal);
        public override bool HoldsNonDefault(JSONClass jc) => jc.HasKey(key) && !equals(read(jc[key]), defaultVal);
        public override void ReadPlayer(JSONClass jc) => player = jc.HasKey(key) ? read(jc[key]) : defaultVal;
        public override void ReadLive(JSONClass jc) => Apply(jc.HasKey(key) ? read(jc[key]) : defaultVal);
        public override void WriteLive(JSONClass jc) => write(jc, key, get());
        public override void ApplyPlayer() => Apply(player);
        public override void ResetPlayer() => player = defaultVal;

        private void Apply(T value)
        {
            set(value);
            applied = get();
        }

        public override bool CaptureIfChanged()
        {
            var live = get();
            if (equals(live, applied)) return false;
            applied = live;
            player = live;
            return true;
        }

        public override bool DiffersFromLoaded() => !equals(get(), loaded);

        public override void SyncApplied()
        {
            applied = get();
            loaded = applied;
            loadedSetByScene = setByScene;
        }
    }

    private readonly List<Entry> _entries = new List<Entry>();
    private bool _applying;

    public void Add(JSONStorableBool storable)
    {
        Add(storable.name, () => storable.val, v => storable.val = v, storable.defaultVal,
            n => n.Value == "true",
            (jc, k, v) => jc[k] = v ? "true" : "false",
            (a, b) => a == b);
        var callback = storable.setCallbackFunction;
        storable.setCallbackFunction = val =>
        {
            if (callback != null) callback(val);
            Changed();
        };
    }

    public void Add(JSONStorableFloat storable)
    {
        Add(storable.name, () => storable.val, v => storable.val = v, storable.defaultVal,
            n => ParseFloat(n.Value, storable.defaultVal),
            (jc, k, v) => jc[k] = v.ToString(CultureInfo.InvariantCulture),
            // Not Mathf.Approximately: in VaM it reports 0 and 0 as different.
            (a, b) => Math.Abs(a - b) < 0.000001f);
        var callback = storable.setCallbackFunction;
        storable.setCallbackFunction = val =>
        {
            if (callback != null) callback(val);
            Changed();
        };
    }

    public void Add(JSONStorableStringChooser storable)
    {
        Add(storable.name, () => storable.val, v => storable.val = v, storable.defaultVal,
            n => n.Value,
            (jc, k, v) => jc[k] = v,
            (a, b) => a == b);
        var callback = storable.setCallbackFunction;
        storable.setCallbackFunction = val =>
        {
            if (callback != null) callback(val);
            Changed();
        };
    }

    // The next three are for values without a storable. Their setter must call Changed() when the player changes them.
    public void Add(string key, Func<bool> get, Action<bool> set, bool defaultVal)
    {
        Add(key, get, set, defaultVal,
            n => n.Value == "true",
            (jc, k, v) => jc[k] = v ? "true" : "false",
            (a, b) => a == b);
    }

    public void Add(string key, Func<Vector3> get, Action<Vector3> set)
    {
        Add(key, get, set, Vector3.zero,
            n => n.ToVector3(Vector3.zero),
            (jc, k, v) => jc[k] = v.ToJSON(),
            (a, b) => a == b);
    }

    public void Add(string key, Func<KeyCode> get, Action<KeyCode> set)
    {
        Add(key, get, set, KeyCode.None,
            n => ParseKeyCode(n.Value),
            (jc, k, v) => jc[k] = v.ToString(),
            (a, b) => a == b);
    }

    private void Add<T>(string key, Func<T> get, Action<T> set, T defaultVal, Func<JSONNode, T> read, Action<JSONClass, string, T> write, Func<T, T, bool> equals)
    {
        _entries.Add(new Entry<T>
        {
            key = key,
            get = get,
            set = set,
            defaultVal = defaultVal,
            read = read,
            write = write,
            equals = equals,
            player = defaultVal,
            applied = defaultVal,
            loaded = defaultVal,
        });
    }

    // A value only becomes the scene's when it ends up different from the one loaded, because the wizard changes
    // some values and puts them back.
    public void Changed()
    {
        if (_applying) return;
        foreach (var e in _entries)
        {
            if (e.CaptureIfChanged())
                e.setByScene = e.loadedSetByScene || e.DiffersFromLoaded();
        }
    }

    // For changes that are the player's and not the scene's, such as calibration.
    public void ChangeWithoutMarking(Action change)
    {
        _applying = true;
        try
        {
            change();
            foreach (var e in _entries)
            {
                e.CaptureIfChanged();
                e.SyncApplied();
            }
        }
        finally
        {
            _applying = false;
        }
    }

    public bool IsSetByScene(string key)
    {
        return _entries.Any(e => e.key == key && e.setByScene);
    }

    public void StoreJSON(JSONClass jc, bool toProfile, bool toScene)
    {
        if (toScene)
        {
            var sceneSet = new JSONArray();
            foreach (var e in _entries.Where(e => e.setByScene))
            {
                e.WriteLive(jc);
                sceneSet.Add(e.key);
            }
            jc[SceneSetKey] = sceneSet;
        }
        else if (toProfile)
        {
            foreach (var e in _entries.Where(e => !e.IsDefaultLive()))
                e.WriteLive(jc);
        }
    }

    public void RestoreFromJSON(JSONClass jc, bool fromProfile, bool fromScene)
    {
        _applying = true;
        try
        {
            if (fromProfile)
            {
                foreach (var e in _entries)
                {
                    e.ReadPlayer(jc);
                    if (!e.setByScene) e.ApplyPlayer();
                }
            }

            if (fromScene)
            {
                var sceneSet = jc.HasKey(SceneSetKey) ? new HashSet<string>(jc[SceneSetKey].AsArray.Childs.Select(c => c.Value)) : null;
                foreach (var e in _entries)
                {
                    e.setByScene = sceneSet != null ? sceneSet.Contains(e.key) : e.HoldsNonDefault(jc);
                    if (e.setByScene)
                        e.ReadLive(jc);
                    else
                        e.ApplyPlayer();
                }
            }

            foreach (var e in _entries)
                e.SyncApplied();
        }
        finally
        {
            _applying = false;
        }
    }

    public void ResetToDefault()
    {
        _applying = true;
        try
        {
            foreach (var e in _entries)
            {
                e.setByScene = false;
                e.ResetPlayer();
                e.ApplyPlayer();
            }

            foreach (var e in _entries)
                e.SyncApplied();
        }
        finally
        {
            _applying = false;
        }
    }

    private static float ParseFloat(string value, float defaultVal)
    {
        float result;
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : defaultVal;
    }

    private static KeyCode ParseKeyCode(string value)
    {
        if (string.IsNullOrEmpty(value)) return KeyCode.None;
        try
        {
            return (KeyCode) Enum.Parse(typeof(KeyCode), value);
        }
        catch (ArgumentException)
        {
            return KeyCode.None;
        }
    }
}
