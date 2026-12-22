using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRoidFallGuys.Game
{
    /// <summary>
    /// Finds the beans that represent the local player: in the menus, while playing, and on result screens.
    /// Game classes are looked up by name, so a game update that changes one of them only costs that one screen.
    /// </summary>
    internal static class BeanFinder
    {
        sealed class Source
        {
            public string Type;
            public string[] Beans;      // members holding a bean; none means the component sits on the bean itself
            public string OnlyIf;       // bool member that must be true
            public Type Resolved;
            public Il2CppSystem.Type Native;
            public bool Missing;
        }

        static readonly Source[] Sources =
        {
            new Source { Type = "MainMenuManager", Beans = new[] { "_menuFallGuy", "_lobbyFallGuy" } },
            new Source { Type = "FallGuysCharacterController", OnlyIf = "IsLocalPlayer" },
            new Source { Type = "RewardScreen3DReferencesHandler", Beans = new[] { "FallGuyGameObject" } },
        };

        static readonly string[] Assemblies = { "MT.FGClient", "TheMultiplayerGuys.FGCommon", "Assembly-CSharp", "Assembly-CSharp-firstpass" };
        static readonly string[] Namespaces =
        {
            "", "FGClient.", "FGClient.UI.", "FG.Common.", "FG.Common.Character.", "FallGuysIK.", "FGClient.VictoryScreen."
        };
        static readonly Dictionary<int, GameObject> Announced = new Dictionary<int, GameObject>();

        public static List<GameObject> LocalBeans()
        {
            var result = new Dictionary<int, GameObject>();
            foreach (var s in Sources)
            {
                if (s.Missing) continue;
                try { Collect(s, result); }
                catch (Exception e)
                {
                    s.Missing = true;
                    Plugin.Logger.LogWarning($"{s.Type} no longer works the way this mod expects, so the avatar will not show there: {e.GetBaseException().Message}");
                }
            }
            foreach (int id in Announced.Keys.ToArray())
            {
                var bean = Announced[id];
                if (bean == null) Announced.Remove(id);
                else if (bean.activeInHierarchy) result[id] = bean;
            }
            return result.Values.ToList();
        }

        static void Collect(Source s, Dictionary<int, GameObject> into)
        {
            if (s.Resolved == null)
            {
                s.Resolved = Find(s.Type) ?? throw new TypeLoadException("class not found");
                s.Native = Il2CppType.From(s.Resolved);
            }
            foreach (var o in Object.FindObjectsOfType(s.Native))
            {
                if (o == null) continue;
                var typed = Activator.CreateInstance(s.Resolved, o.Pointer);
                if (s.OnlyIf != null && !(bool)Read(typed, s.OnlyIf)) continue;
                if (s.Beans == null) { Add(((Component)typed).gameObject); continue; }
                foreach (var member in s.Beans) Add(AsObject(Read(typed, member)));
            }

            void Add(GameObject bean)
            {
                if (bean != null && bean.activeInHierarchy) into[bean.GetInstanceID()] = bean;
            }
        }

        static object Read(object on, string member)
        {
            var p = on.GetType().GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)
                ?? throw new MissingMemberException(on.GetType().Name, member);
            return p.GetValue(on);
        }

        static GameObject AsObject(object value) => value switch
        {
            GameObject g => g,
            Component c => c.gameObject,
            _ => null
        };

        static Type Find(string name)
        {
            var loaded = new List<Assembly>();
            foreach (var a in Assemblies)
            {
                try { loaded.Add(Assembly.Load(a)); }
                catch (Exception) { }
            }
            foreach (var a in loaded)
                foreach (var ns in Namespaces)
                {
                    var t = a.GetType(ns + name, false);
                    if (t != null) return t;
                }
            foreach (var a in loaded)
            {
                Type[] all;
                try { all = a.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = e.Types; }
                var t = all.FirstOrDefault(x => x != null && x.Name == name);
                if (t != null) return t;
            }
            return null;
        }

        // ── moments the game tells us about directly ─────────────────────────

        public static void Patch(string id)
        {
            var harmony = new Harmony(id);
            // the pose is only final after these two have run
            Try("FallGuyIkController", "LateUpdate", nameof(AfterPose));
            Try("RagdollController", "UpdateJoints", nameof(AfterPose));
            // qualified / eliminated wall, and the celebration preview in the customiser
            Try("CellBehaviour", "AddFallGuy", nameof(AfterAddToCell));
            Try("CelebrationPreview", "CustomiseFallGuy", nameof(AfterPreview));

            void Try(string type, string method, string handler)
            {
                try
                {
                    var target = AccessTools.Method(Find(type) ?? throw new TypeLoadException("class not found"), method) ?? throw new MissingMethodException(type, method);
                    harmony.Patch(target, postfix: new HarmonyMethod(typeof(BeanFinder).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)));
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Skipping {type}.{method}: {e.GetBaseException().Message}"); }
            }
        }

        static void AfterPose(Component __instance) => Mod.BeanMovedAgain(__instance);

        static void AfterAddToCell(Component __instance, Transform __0)
        {
            try { if (__0 != null && (bool)Read(__instance, "_localPlayer")) Announce(__0.gameObject); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Result screen: {e.GetBaseException().Message}"); }
        }

        static void AfterPreview(GameObject __0) => Announce(__0);

        static void Announce(GameObject bean)
        {
            if (bean != null) Announced[bean.GetInstanceID()] = bean;
        }
    }
}
