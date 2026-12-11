using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilksongAutoParry.Logic
{
    /// <summary>
    /// 生成怪物（测试用）。做法和 Silksong DebugMod 的 Clone 一样：复制场景里已有的敌人。
    ///
    /// 1. 收集样本：每进一个场景（等 1.5 秒让敌人生成完），把场景里每种敌人（带 HealthManager 的对象）复制一份，
    ///    放进一个 DontDestroyOnLoad 的隐藏容器。容器是「未激活」的，复制进去的对象不会运行 Awake，就是一份静止的样本。
    ///    样本会删掉所有 Persistent* 组件：它们负责把「这只怪死没死」记进存档，不删的话打死复制体可能被记成原来那只死了。
    /// 2. 生成：从样本 Instantiate 一份放到大黄蜂前方，脱离容器后对象被激活，正常跑 Awake/Start，和场景里的原版敌人一样。
    ///
    /// 只能生成「这次启动游戏后去过的场景里出现过」的敌人。样本容器跨热更新保留。
    /// </summary>
    internal static class Spawner
    {
        private const string RootName = "AutoParry_EnemyTemplates";
        private static Transform store;
        private static readonly SortedDictionary<string, GameObject> templates = new SortedDictionary<string, GameObject>();
        private static readonly List<GameObject> spawned = new List<GameObject>();

        public static bool MenuOpen;
        private static Vector2 scroll;
        private static bool savedCursorVisible;
        private static CursorLockMode savedLock;

        public static IEnumerable<string> Names => templates.Keys;

        public static void Init()
        {
            var root = GameObject.Find(RootName);
            if (root == null)
            {
                root = new GameObject(RootName);
                UnityEngine.Object.DontDestroyOnLoad(root);
                var s = new GameObject("store");
                s.transform.SetParent(root.transform, false);
                s.SetActive(false);
            }
            store = root.transform.Find("store");
            templates.Clear();
            foreach (Transform t in store)
            {
                // 旧版本把生成出来的复制体也当成了样本，这里清掉
                if (t.name.Contains("(AutoParry)")) { UnityEngine.Object.Destroy(t.gameObject); continue; }
                templates[t.name] = t.gameObject;
            }
            SceneManager.activeSceneChanged += OnSceneChanged;
            Entry.Host.StartCoroutine(CaptureLater(0.5f));
        }

        public static void Unload()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            if (MenuOpen) SetMenu(false);
        }

        private static void OnSceneChanged(Scene a, Scene b)
        {
            spawned.Clear(); // 换场景时上一个场景的复制体已经随场景销毁
            if (Entry.Host) Entry.Host.StartCoroutine(CaptureLater(1.5f));
        }

        private static IEnumerator CaptureLater(float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            try { Capture(); } catch (Exception e) { Entry.Log.LogWarning("收集怪物样本出错：" + e.Message); }
        }

        /// <summary>"Bone Goomba (3)" / "Bone Goomba(Clone)" → "Bone Goomba"</summary>
        private static string CleanName(string n)
        {
            n = n.Replace("(Clone)", "").Replace("(AutoParry)", "");
            n = Regex.Replace(n, @"\s*\(\d+\)\s*$", "");
            n = Regex.Replace(n, @"\s+\d+$", "");
            return n.Trim();
        }

        public static int Capture()
        {
            if (store == null) return 0;
            var gm = GameManager.instance;
            if (gm == null || !gm.IsGameplayScene()) return 0;
            int added = 0;
            var all = UnityEngine.Object.FindObjectsByType<HealthManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var hm in all)
            {
                if (hm == null || hm.isDead) continue;
                var go = hm.gameObject;
                if (!go.scene.IsValid() || go.transform.IsChildOf(store)) continue;   // 样本自己 / 资源
                if (spawned.Contains(go) || go.name.Contains("(AutoParry)")) continue;
                string name = CleanName(go.name);
                if (string.IsNullOrEmpty(name) || templates.ContainsKey(name)) continue;

                var t = UnityEngine.Object.Instantiate(go, store);   // 容器未激活 → 不会跑 Awake
                t.name = name;
                foreach (var mb in t.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb != null && mb.GetType().Name.StartsWith("Persistent"))
                    {
                        try { UnityEngine.Object.DestroyImmediate(mb); } catch { }
                    }
                }
                // 样本可能是从已经受过伤的怪复制的：把血量还原成初始值
                var thm = t.GetComponent<HealthManager>();
                var initHp = AccessTools.Field(typeof(HealthManager), "initHp");
                if (thm != null && initHp != null && initHp.GetValue(thm) is int ih && ih > 0) thm.hp = ih;
                templates[name] = t;
                added++;
            }
            if (added > 0) Entry.Log.LogInfo($"收集到 {added} 种新怪物样本（场景 {gm.sceneName}），共 {templates.Count} 种");
            return added;
        }

        public static GameObject Spawn(string name)
        {
            var hc = HeroController.instance;
            if (hc == null || !templates.TryGetValue(name, out var t) || t == null) return null;
            float dir = hc.cState.facingRight ? 1f : -1f;
            Vector3 pos = hc.transform.position + new Vector3(4f * dir, 1f, 0f);
            pos.z = t.transform.position.z;
            var go = UnityEngine.Object.Instantiate(t, pos, t.transform.rotation);   // 不带父节点 → 激活，正常初始化
            go.name = name + " (AutoParry)";
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, SceneManager.GetActiveScene());
            spawned.Add(go);
            Entry.Log.LogInfo($"生成怪物：{name} @ {pos}");
            return go;
        }

        public static int DespawnAll()
        {
            int n = 0;
            foreach (var go in spawned) if (go != null) { UnityEngine.Object.Destroy(go); n++; }
            spawned.Clear();
            return n;
        }

        public static void ToggleMenu() => SetMenu(!MenuOpen);

        private static void SetMenu(bool open)
        {
            if (open == MenuOpen) return;
            MenuOpen = open;
            // 游戏里鼠标是隐藏的，菜单开着时显示出来方便点
            if (open) { savedCursorVisible = Cursor.visible; savedLock = Cursor.lockState; Cursor.visible = true; Cursor.lockState = CursorLockMode.None; }
            else { Cursor.visible = savedCursorVisible; Cursor.lockState = savedLock; }
        }

        public static void OnGUI()
        {
            if (!MenuOpen) return;
            if (!Cursor.visible) Cursor.visible = true;
            GUILayout.BeginArea(new Rect(20, 80, 340, Screen.height - 160), GUI.skin.box);
            GUILayout.Label($"生成怪物（{Settings.SpawnMenuKey.Value} 关闭）  样本 {templates.Count} 种，已生成 {spawned.Count(g => g != null)} 只");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("重新收集当前场景")) Capture();
            if (GUILayout.Button("清除已生成")) DespawnAll();
            GUILayout.EndHorizontal();
            if (templates.Count == 0) GUILayout.Label("还没有样本：去有怪的地方转一圈，进场景时会自动收集");
            scroll = GUILayout.BeginScrollView(scroll);
            foreach (var name in templates.Keys.ToList())
                if (GUILayout.Button(name)) Spawn(name);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
