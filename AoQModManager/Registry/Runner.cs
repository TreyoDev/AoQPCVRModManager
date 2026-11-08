// AoQ Mod Manager v2: main-thread pump for the update engine (WP6). Coroutines (UnityWebRequest), worker-thread jobs
// (hashing, parsing, unzip) and their completions marshalled back to the main thread. Lives on the manager's
// DontDestroyOnLoad host object. Every callback is wrapped: an exception is logged once per key, never thrown on.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

namespace AoQModManager.Registry
{
    internal sealed class Runner : MonoBehaviour
    {
        private static Runner I;
        private static readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();
        internal static event Action Tick;     // once per frame, main thread (cheap checks only)

        internal static void Create(GameObject host)
        {
            if (I == null) I = host.AddComponent<Runner>();
        }

        internal static bool Ready => I != null;

        /// From any thread: run a on the main thread next frame.
        internal static void Post(Action a) { if (a != null) queue.Enqueue(a); }

        internal static Coroutine Go(IEnumerator e)
        {
            if (I == null) { Plugin.LogOnce("Runner.none", "update engine runner missing, coroutine not started"); return null; }
            return I.StartCoroutine(Guard(e));
        }

        /// work on the thread pool, then done(error or null) on the main thread.
        internal static void Worker(string what, Action work, Action<Exception> done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Exception err = null;
                try { work(); } catch (Exception e) { err = e; }
                Post(() => done?.Invoke(err));
            });
        }

        /// Wraps a coroutine so an exception in MoveNext is logged instead of silently stopping it.
        private static IEnumerator Guard(IEnumerator e)
        {
            while (true)
            {
                object cur;
                try
                {
                    if (!e.MoveNext()) yield break;
                    cur = e.Current;
                }
                catch (Exception ex)
                {
                    Plugin.LogOnce("Runner.co:" + ex.GetType().Name + ex.Message, "update engine coroutine failed: " + ex);
                    yield break;
                }
                yield return cur;
            }
        }

        private void Update()
        {
            int n = 0;
            while (n++ < 64 && queue.TryDequeue(out var a))
            {
                try { a(); }
                catch (Exception e) { Plugin.LogOnce("Runner.post:" + e.GetType().Name + e.Message, "update engine callback failed: " + e); }
            }
            var t = Tick;
            if (t != null)
            {
                try { t(); }
                catch (Exception e) { Plugin.LogOnce("Runner.tick:" + e.Message, "update engine tick failed: " + e); }
            }
        }
    }
}
