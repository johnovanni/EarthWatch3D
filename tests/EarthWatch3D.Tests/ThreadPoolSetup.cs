using System.Runtime.CompilerServices;

namespace EarthWatch3D.Tests;

internal static class ThreadPoolSetup
{
    /// <summary>
    /// Many tests block pool threads while they wait for background work. With the default minimum (one thread per
    /// core) the pool adds threads slowly, so that background work can starve and a read times out for no reason
    /// in the code under test. Raising the minimum once, before any test runs, lets the pool add threads at once.
    /// </summary>
    [ModuleInitializer]
    internal static void KeepEnoughPoolThreads() => ThreadPool.SetMinThreads(64, 64);
}
