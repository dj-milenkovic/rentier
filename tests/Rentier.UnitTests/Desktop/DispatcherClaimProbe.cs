// TEMPORARY diagnostic for the Windows-only headless flake — remove before merging.
using System.Reflection;
using Avalonia.Threading;
using HarmonyLib;
using Xunit;

namespace Rentier.UnitTests.Desktop;

internal static class DispatcherClaimProbe
{
    private static readonly FieldInfo UiField =
        typeof(Dispatcher).GetField("s_uiThread", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly object Gate = new();
    private static readonly HashSet<string> SeenStacks = [];
    private static Thread? s_sessionThread;
    private static bool s_installed;

    public static string LogPath { get; } =
        Environment.GetEnvironmentVariable("DISPATCHER_PROBE_LOG")
        ?? Path.Combine(Path.GetTempPath(), "rentier-dispatcher-probe.log");

    public static void Install()
    {
        s_sessionThread ??= Thread.CurrentThread;
        if (s_installed) return;
        s_installed = true;
        var ctor = typeof(Dispatcher).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 1);
        new Harmony("rentier.dispatcher-probe").Patch(ctor,
            prefix: new HarmonyMethod(typeof(DispatcherClaimProbe).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static)));
        Write($"probe installed; session thread {s_sessionThread.ManagedThreadId}");
    }

    private static void Prefix()
    {
        var t = Thread.CurrentThread;
        if (t == s_sessionThread) return;
        var claims = UiField.GetValue(null) is null;
        var stack = Environment.StackTrace;
        lock (Gate)
        {
            if (!claims && !SeenStacks.Add(stack)) return;
        }
        string test;
        try { test = TestContext.Current?.Test?.TestDisplayName ?? "<none>"; } catch { test = "<unavailable>"; }
        Write($"Dispatcher created off session thread: thread={t.ManagedThreadId} name='{t.Name}' pool={t.IsThreadPoolThread} " +
              $"CLAIMS_UI_THREAD={claims} test='{test}'\n{stack}");
    }

    private static void Write(string msg)
    {
        lock (Gate)
            File.AppendAllText(LogPath, $"[{DateTime.UtcNow:HH:mm:ss.fff}] {msg}\n----\n");
    }
}
