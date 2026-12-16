namespace EarthWatch3D.Tests;

/// <summary>Runs WPF view code on a dedicated STA thread and rethrows its exception.</summary>
internal static class Sta
{
    public static void Run(Action work)
    {
        Exception? error = null;
        var t = new Thread(() => { try { work(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}

/// <summary>
/// The collection of the tests that make windows, cards and bars. They run one after another: WPF reads the compiled XAML from
/// one stream list for the whole process, which fails now and then when two threads load views at the same time.
/// </summary>
[CollectionDefinition(Name)]
public class ViewTests
{
    public const string Name = "Views";
}
