using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Platform;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// A long double-click window (10 s) for one headless test, so a real double click whose first
/// click does heavy work stays one double click however slow the machine is.
/// <para>
/// Why it exists: Avalonia counts a press as the second of a double click when it comes within the
/// platform's double-click time of the first (<c>MouseDevice.MouseDown</c>). On a real platform
/// the press is timestamped when the user presses, so a slow first click never splits a double
/// click. Headless stamps a press when the test sends it (<c>HeadlessWindowImpl.Timestamp</c>, a
/// stopwatch), after the first click's work (an undo, a reload, a render) has run; on a loaded
/// machine that can take longer than the 500 ms default, and the test's double click becomes two
/// single clicks. That is a test artifact, so the time is widened for the test, not the app.
/// </para>
/// <para>
/// How: Avalonia reads the double-click time from the locator's <see cref="IPlatformSettings"/> at
/// every press. Its reference assembly hides the locator from user code and keeps the settings from
/// being implemented, so this reaches <c>AvaloniaLocator.CurrentMutable</c> by reflection and binds
/// a runtime proxy that forwards every member to the platform's own settings, but for a 10 s mouse
/// double-click time. Each headless test runs in its own locator scope; the original binding is
/// restored on dispose all the same.
/// </para>
/// <para>
/// If an Avalonia update breaks it, it throws, naming what it looked for: find the new seam (where
/// the click count reads its time, or where headless takes its timestamps). Never skip, retry or
/// loosen the tests that use it.
/// </para>
/// </summary>
internal static class HeadlessClicks
{
    /// <summary>The double-click time inside the scope.</summary>
    public static readonly TimeSpan LongWindow = TimeSpan.FromSeconds(10);

    private const string ExpectedAvalonia = "Avalonia 12.1.1";

    /// <summary>Widens the mouse double-click time to <see cref="LongWindow"/> until disposed.</summary>
    public static IDisposable LongDoubleClickWindow()
    {
        var locator = Locator();
        var original = Resolve(locator)
            ?? throw Broken("an IPlatformSettings bound in the locator (the headless platform binds DefaultPlatformSettings)");

        IPlatformSettings proxy;
        try
        {
            proxy = LongDoubleClickSettings.Over(original);
        }
        catch (Exception error)
        {
            throw Broken($"a runtime proxy over IPlatformSettings ({error.GetType().Name}: {error.Message})");
        }

        Bind(locator, proxy);
        try
        {
            if (!ReferenceEquals(Resolve(locator), proxy)
                || proxy.GetDoubleTapTime(PointerType.Mouse) != LongWindow)
            {
                throw Broken("the rebind of IPlatformSettings to take effect in AvaloniaLocator.CurrentMutable");
            }
        }
        catch
        {
            Bind(locator, original);
            throw;
        }

        return new Restore(locator, original);
    }

    private static object Locator()
        => typeof(AvaloniaLocator).GetProperty("CurrentMutable", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw Broken("the static property AvaloniaLocator.CurrentMutable");

    private static IPlatformSettings? Resolve(object locator)
    {
        var getService = locator.GetType().GetMethod("GetService", BindingFlags.Public | BindingFlags.Instance, [typeof(Type)])
            ?? throw Broken("the method AvaloniaLocator.GetService(Type)");
        return getService.Invoke(locator, [typeof(IPlatformSettings)]) as IPlatformSettings;
    }

    private static void Bind(object locator, IPlatformSettings settings)
    {
        var bind = locator.GetType().GetMethod("Bind", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
            ?? throw Broken("the method AvaloniaLocator.Bind<T>()");
        var registration = bind.MakeGenericMethod(typeof(IPlatformSettings)).Invoke(locator, null)
            ?? throw Broken("the registration helper AvaloniaLocator.Bind<IPlatformSettings>() returns");
        var toConstant = registration.GetType().GetMethod("ToConstant", BindingFlags.Public | BindingFlags.Instance)
            ?? throw Broken("the method AvaloniaLocator.RegistrationHelper<T>.ToConstant<TImpl>(TImpl)");
        toConstant.MakeGenericMethod(typeof(IPlatformSettings)).Invoke(registration, [settings]);
    }

    private static InvalidOperationException Broken(string lookedFor)
        => new($"HeadlessClicks could not find {lookedFor}. It was written against {ExpectedAvalonia}; "
            + "Avalonia has moved it. Find the new seam (see HeadlessClicks' doc comment); never skip the tests.");

    private sealed class Restore(object locator, IPlatformSettings original) : IDisposable
    {
        public void Dispose() => Bind(locator, original);
    }
}

/// <summary>
/// The platform's own settings with a long mouse double-click time: a runtime proxy, since
/// Avalonia's reference assembly keeps <see cref="IPlatformSettings"/> from being implemented in
/// user code. The double-click time for the mouse is <see cref="HeadlessClicks.LongWindow"/>; every
/// other member goes to the settings it wraps.
/// </summary>
public class LongDoubleClickSettings : DispatchProxy
{
    private IPlatformSettings? _inner;

    internal static IPlatformSettings Over(IPlatformSettings inner)
    {
        var proxy = Create<IPlatformSettings, LongDoubleClickSettings>();
        ((LongDoubleClickSettings)(object)proxy)._inner = inner;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IPlatformSettings.GetDoubleTapTime)
            && args is [PointerType.Mouse])
        {
            return HeadlessClicks.LongWindow;
        }

        try
        {
            return targetMethod?.Invoke(_inner, args);
        }
        catch (TargetInvocationException error) when (error.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}
