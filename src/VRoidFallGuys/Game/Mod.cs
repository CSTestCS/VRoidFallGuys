using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using VRoidFallGuys.Core;

namespace VRoidFallGuys.Game
{
    /// <summary>Loads the chosen avatar and keeps one copy of it on each of the local player's beans.</summary>
    internal static class Mod
    {
        static Task<VrmModel> _loading;
        static string _loadingPath;
        static AvatarAsset _asset, _building;
        static bool _started, _reportErrors;
        static float _nextScan;
        static readonly Dictionary<int, Wearer> Wearers = new Dictionary<int, Wearer>();
        static readonly HashSet<string> Reported = new HashSet<string>();

        internal static string AvatarFolder => Path.Combine(Path.GetDirectoryName(typeof(Mod).Assembly.Location) ?? ".", "Avatars");

        internal static void Update() => Guard("update", () =>
        {
            if (!_started) { _started = true; LoadChosen(); }

            string picked = FileDialog.TakeResult();
            if (picked != null)
            {
                Plugin.AvatarPath.Value = picked;
                Plugin.ShowAvatar.Value = true;
                Load(picked, true);
            }
            if (Input.GetKeyDown(Plugin.PickKey.Value)) FileDialog.Open(AvatarFolder);
            if (Input.GetKeyDown(Plugin.ToggleKey.Value))
            {
                Plugin.ShowAvatar.Value = !Plugin.ShowAvatar.Value;
                _nextScan = 0;
            }

            ContinueLoading();
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.5f;
                Scan();
            }
        });

        internal static void LateUpdate() => Guard("pose", () =>
        {
            foreach (var w in Wearers.Values) w.Follow(true);
        });

        /// <summary>The game moved a bean's joints after LateUpdate; copy the final pose.</summary>
        internal static void BeanMovedAgain(Component part) => Guard("late pose", () =>
        {
            if (Wearers.Count == 0) return;
            foreach (var w in Wearers.Values)
                if (w.Owns(part)) { w.Follow(false); return; }
        });

        static void LoadChosen()
        {
            string path = Plugin.AvatarPath.Value;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                if (!string.IsNullOrWhiteSpace(path)) Plugin.Logger.LogWarning($"The chosen avatar is gone: {path}");
                Directory.CreateDirectory(AvatarFolder);
                path = Directory.EnumerateFiles(AvatarFolder, "*.vrm").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            }
            if (path != null) Load(path, false);
        }

        static void Load(string path, bool reportErrors)
        {
            float height = BeanRig.Height * Plugin.Height.Value;
            _loadingPath = path;
            _reportErrors = reportErrors;
            _loading = Task.Run(() => VrmModel.Load(path, height));
        }

        static void ContinueLoading()
        {
            if (_loading != null && _loading.IsCompleted)
            {
                var done = _loading;
                _loading = null;
                if (done.IsFaulted) { Fail(done.Exception?.GetBaseException()); return; }
                _building?.Destroy();
                _building = new AvatarAsset(done.Result);
                Plugin.Logger.LogInfo($"Loaded {Path.GetFileName(_loadingPath)}");
            }
            if (_building == null) return;
            try { if (!_building.BuildStep()) return; }
            catch (Exception e) { _building.Destroy(); _building = null; Fail(e); return; }

            foreach (var w in Wearers.Values) w.Destroy();
            Wearers.Clear();
            _asset?.Destroy();
            _asset = _building;
            _building = null;
            _nextScan = 0;
        }

        static void Fail(Exception e)
        {
            Plugin.Logger.LogError($"Could not load {_loadingPath}: {e}");
            string why = e is InvalidDataException || e is IOException || e is UnauthorizedAccessException ? e.Message : "The file could not be read as a VRM avatar.";
            if (_reportErrors) FileDialog.Message($"{Path.GetFileName(_loadingPath)} could not be used.\n\n{why}");
        }

        static void Scan()
        {
            var beans = BeanFinder.LocalBeans();

            // first launch: nobody reads manuals, so ask straight away
            if (beans.Count > 0 && _asset == null && _building == null && _loading == null && !Plugin.Asked.Value)
            {
                Plugin.Asked.Value = true;
                FileDialog.Open(AvatarFolder);
            }

            var alive = new HashSet<int>();
            if (_asset != null && Plugin.ShowAvatar.Value)
                foreach (var bean in beans)
                {
                    int id = bean.GetInstanceID();
                    alive.Add(id);
                    if (!Wearers.TryGetValue(id, out var w)) Wearers[id] = w = new Wearer(_asset, bean);
                    w.Refresh();
                }

            foreach (int id in Wearers.Keys.ToArray())
            {
                // a bean that is merely switched off for now keeps its avatar
                if (alive.Contains(id) || (Plugin.ShowAvatar.Value && Wearers[id].Dormant)) continue;
                Wearers[id].Destroy();
                Wearers.Remove(id);
            }
        }

        // An exception escaping into the game every frame would flood the log and hurt performance.
        static void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                if (Reported.Add(what + e.GetType().Name + e.Message)) Plugin.Logger.LogError($"{what}: {e}");
            }
        }
    }
}
