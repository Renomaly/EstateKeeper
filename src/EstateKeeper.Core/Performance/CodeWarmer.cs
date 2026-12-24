using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace EstateKeeper.Core.Performance;

/// <summary>
/// Compiles a program's methods ahead of time, so the first open of a page doesn't compile them on the game thread. .NET
/// compiles each method the first time it's called; compiling the same methods on a background thread takes the same work
/// off that first call. It never runs the methods, only compiles them.
/// </summary>
/// <remarks>
/// .NET's own lists and queries are compiled anew for every kind of value they hold, which this leaves to the first call:
/// following every method into them compiled 50,000 more of them, for 190 MB.
/// </remarks>
/// <param name="follow">The starts of the names of types whose methods are compiled as well where one of the others calls them.</param>
/// <param name="token">Stops the work early.</param>
public sealed class CodeWarmer(IReadOnlyList<string>? follow = null, CancellationToken token = default)
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly OpCode[] Short = new OpCode[256];
    private static readonly OpCode[] Long = new OpCode[256];

    private readonly HashSet<(nint Method, nint Type)> seen = [];
    private readonly Stack<MethodBase> next = [];

    static CodeWarmer()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode code)
            {
                (code.Size == 1 ? Short : Long)[code.Value & 0xFF] = code;
            }
        }
    }

    /// <summary>Gets how many methods were compiled so far.</summary>
    public int Count { get; private set; }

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
    /// external), and what they call. A method that can't be prepared is skipped. Stops early when cancelled.
    /// </summary>
    /// <param name="types">The types.</param>
    public void Prepare(IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        foreach (var type in types)
        {
            if (type.ContainsGenericParameters || type.IsInterface)
            {
                continue;
            }

            Add(type);
            while (next.TryPop(out var method))
            {
                if (token.IsCancellationRequested)
                {
                    next.Clear();
                    return;
                }

                Compile(method);
            }
        }
    }

    /// <summary>Gets the methods and constructors a method's code names, as far as they can be found.</summary>
    /// <param name="method">The method.</param>
    public static IReadOnlyList<MethodBase> CalledBy(MethodBase method)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } code)
        {
            return [];
        }

        var ofType = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
        var ofMethod = method.IsGenericMethod ? method.GetGenericArguments() : null;
        List<MethodBase> found = [];
        for (var at = 0; at < code.Length;)
        {
            var part = code[at++];
            var step = part == 0xFE && at < code.Length ? Long[code[at++]] : Short[part];
            if (step.OperandType == OperandType.InlineMethod && at + 4 <= code.Length)
            {
                try
                {
                    if (method.Module.ResolveMethod(BitConverter.ToInt32(code, at), ofType, ofMethod) is { } called)
                    {
                        found.Add(called);
                    }
                }
                catch (Exception)
                {
                    // Something of an optional assembly, say. It compiles on first call, as everything did before.
                }
            }

            at += step.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch when at + 4 <= code.Length => 4 + (4 * BitConverter.ToInt32(code, at)),
                _ => 4,
            };
        }

        return found;
    }

    private void Add(Type type)
    {
        foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            Add(method);
        }
    }

    private void Add(MethodBase method)
    {
        if (method.IsAbstract || method.ContainsGenericParameters
            || (method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0
            || (method.Attributes & MethodAttributes.PinvokeImpl) != 0)
        {
            return;
        }

        if (seen.Add((method.MethodHandle.Value, method.DeclaringType?.TypeHandle.Value ?? 0)))
        {
            next.Push(method);
        }
    }

    private void Compile(MethodBase method)
    {
        try
        {
            var ofType = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : [];
            var ofMethod = method.IsGenericMethod ? method.GetGenericArguments() : [];
            if (ofType.Length + ofMethod.Length == 0)
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
            else
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle, [.. ofType.Concat(ofMethod).Select(t => t.TypeHandle)]);
            }

            Count++;
            foreach (var called in CalledBy(method))
            {
                Follow(called);
            }
        }
        catch (Exception)
        {
            // Nothing to gain by failing (a type from an optional assembly, say): this method just compiles on first call,
            // as before.
        }
    }

    private void Follow(MethodBase called)
    {
        if (called.DeclaringType is { IsArray: false, FullName: { } name } && follow?.Any(f => name.StartsWith(f, StringComparison.Ordinal)) == true)
        {
            Add(called);
        }
    }
}
