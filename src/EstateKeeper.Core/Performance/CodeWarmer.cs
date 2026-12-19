using System.Reflection;
using System.Runtime.CompilerServices;

namespace EstateKeeper.Core.Performance;

/// <summary>
/// Compiles methods ahead of their first call, on whatever thread calls it. The first draw of a tab runs hundreds of
/// methods for the first time, and compiling them on the game thread is most of a first-open hitch (QA on PR 49: Plots
/// about 150 ms and Overview about 120 ms on first open, against a few ms once compiled).
/// </summary>
public static class CodeWarmer
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>Gets the types of an assembly in the given namespaces (and below), nested and compiler-made types included.</summary>
    public static IEnumerable<Type> TypesIn(Assembly assembly, params string[] namespaces)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }

        return types.OfType<Type>().Where(t => t.Namespace is { } ns && namespaces.Any(n => ns == n || ns.StartsWith(n + ".", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Compiles every method and constructor of the types that can be compiled on its own (not abstract, not generic, not
    /// external). A method that can't be prepared is skipped. Stops early when cancelled. Returns how many were compiled.
    /// </summary>
    public static int Prepare(IEnumerable<Type> types, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(types);
        var count = 0;
        foreach (var type in types)
        {
            if (type.ContainsGenericParameters || type.IsInterface)
            {
                continue;
            }

            foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            {
                if (token.IsCancellationRequested)
                {
                    return count;
                }

                if (method.IsAbstract || method.ContainsGenericParameters
                    || (method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0
                    || (method.Attributes & MethodAttributes.PinvokeImpl) != 0)
                {
                    continue;
                }

                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    count++;
                }
                catch (Exception)
                {
                    // Nothing to gain by failing (a type from an optional assembly, say): this method just compiles on
                    // first call, as before.
                }
            }
        }

        return count;
    }
}
