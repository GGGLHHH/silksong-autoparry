using System;
using System.IO;
using System.Reflection;
using BepInEx;
using Mono.Cecil;
using UnityEngine;

namespace SilksongAutoParry
{
    /// <summary>
    /// 很薄的加载器，本身基本不改。真正的逻辑在 BepInEx/autoparry-logic/SilksongAutoParry.Logic.dll：
    /// 每秒看一次这个文件的修改时间，变了就把新版读进内存加载，撤掉旧版的补丁，换成新版。
    ///
    /// 为什么这样做：Unity 的 Mono 运行时卸载不了已经加载的 dll，而且 BepInEx 直接加载的插件文件会被锁住，
    /// 改了只能重启游戏。这里改成「读字节再加载」，文件不会被锁，编译器随时能覆盖它；
    /// 旧版本留在内存里不再被调用（每次几百 KB，可以忽略）。
    /// </summary>
    [BepInPlugin("local.silksong.autoparry", "Auto Parry", BuildInfo.Version)]
    public class Loader : BaseUnityPlugin
    {
        private string logicPath;
        private DateTime loadedStamp;
        private DateTime failedStamp;
        private float nextCheck;

        private Action logicUpdate;
        private Action logicOnGui;
        private Action logicUnload;

        private void Awake()
        {
            logicPath = Path.Combine(Path.Combine(Paths.BepInExRootPath, "autoparry-logic"), "SilksongAutoParry.Logic.dll");
            Reload();
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 1f;
                if (File.Exists(logicPath))
                {
                    DateTime stamp = File.GetLastWriteTimeUtc(logicPath);
                    // 刚写入的文件可能还没写完：至少等它半秒没再变化
                    if (stamp != loadedStamp && stamp != failedStamp && (DateTime.UtcNow - stamp).TotalSeconds > 0.5)
                        Reload();
                }
            }
            Call(logicUpdate, "Update");
        }

        private void OnGUI() => Call(logicOnGui, "OnGUI");

        private void OnDestroy() => Call(logicUnload, "Unload");

        private void Call(Action a, string what)
        {
            if (a == null) return;
            try { a(); }
            catch (Exception e)
            {
                // 逻辑出错就停用它，等下一次热更新；不让异常每帧刷屏
                Logger.LogError($"逻辑 {what} 出错，已停用，修好后重新编译即可：{e}");
                logicUpdate = logicOnGui = null;
            }
        }

        private void Reload()
        {
            if (!File.Exists(logicPath))
            {
                Logger.LogError("找不到逻辑 dll：" + logicPath);
                return;
            }
            DateTime stamp = File.GetLastWriteTimeUtc(logicPath);
            Assembly asm;
            try
            {
                // 每次加载前给程序集改个唯一的名字，避免和内存里的旧版本重名
                byte[] raw = File.ReadAllBytes(logicPath);
                using (var input = new MemoryStream(raw))
                using (var def = AssemblyDefinition.ReadAssembly(input))
                using (var output = new MemoryStream())
                {
                    def.Name.Name = def.Name.Name + "_" + stamp.Ticks;
                    def.Write(output);
                    asm = Assembly.Load(output.ToArray());
                }
            }
            catch (Exception e)
            {
                failedStamp = stamp;
                Logger.LogError("加载逻辑 dll 失败（继续使用旧版）：" + e.Message);
                return;
            }

            Type entry = asm.GetType("SilksongAutoParry.Logic.Entry");
            MethodInfo load = entry?.GetMethod("Load", BindingFlags.Public | BindingFlags.Static);
            if (load == null)
            {
                failedStamp = stamp;
                Logger.LogError("逻辑 dll 里找不到 SilksongAutoParry.Logic.Entry.Load");
                return;
            }

            // 新版本没问题了，才撤掉旧版本
            bool hot = logicUnload != null;
            Call(logicUnload, "Unload");
            StopAllCoroutines();
            logicUpdate = logicOnGui = logicUnload = null;

            try
            {
                load.Invoke(null, new object[] { this, Config, Logger });
            }
            catch (Exception e)
            {
                failedStamp = stamp;
                Logger.LogError("逻辑初始化出错：" + (e.InnerException ?? e));
                return;
            }
            logicUpdate = MakeAction(entry, "Update");
            logicOnGui = MakeAction(entry, "OnGUI");
            logicUnload = MakeAction(entry, "Unload");
            loadedStamp = stamp;
            Logger.LogInfo((hot ? "热更新完成：" : "已加载逻辑：") + stamp.ToLocalTime().ToString("HH:mm:ss") + " 编译的版本");
        }

        private static Action MakeAction(Type t, string name)
        {
            MethodInfo m = t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            return m == null ? null : (Action)Delegate.CreateDelegate(typeof(Action), m);
        }
    }
}
