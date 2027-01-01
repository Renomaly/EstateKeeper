using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;
using EstateKeeper.Windows;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Starts Caretaker as the QA build does: without other plugins, so that he looks at his windows while he's being made.
/// </summary>
public sealed class CaretakerStartTests
{
    [Fact]
    public void He_starts_once_both_of_his_windows_are_there()
    {
        using var caretaker = Start(withSetUp: true);
        Assert.NotNull(caretaker);
    }

    [Fact]
    public void He_needs_the_set_up_window_as_he_starts() =>
        // Why Plugin makes that window first. If he ever manages without it, this and the order in Plugin can go.
        Assert.Throws<NullReferenceException>(() => Start(withSetUp: false));

    private static CaretakerShare Start(bool withSetUp)
    {
        // Only what Plugin has made by then.
        var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        Set(plugin, "<Configuration>k__BackingField", new Configuration());
        var main = new MainWindow(plugin);
        Set(plugin, "mainWindow", main);
        if (withSetUp)
        {
            Set(plugin, "setup", new SetupWindow(plugin));
        }

        return new CaretakerShare(new CaretakerHost(plugin, main), DispatchProxy.Create<ITextureProvider, Nothing>(), DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>(), null);
    }

    private static void Set(Plugin plugin, string field, object value) =>
        typeof(Plugin).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(plugin, value);

    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}
