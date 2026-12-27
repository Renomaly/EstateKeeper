using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Tests.Compatibility;

/// <summary>
/// Builds a saved document with every property set to a distinct, non-default value (two items in every list), so a
/// save/load round trip that loses or changes anything shows up. Deterministic: the same type gives the same values.
/// Also compiled against the stable 0.1.0.349 build to make the compatibility fixtures (see Fixtures/README.md).
/// </summary>
public sealed class ModelFiller
{
    private static readonly DateTimeOffset Start = new(2026, 11, 3, 9, 15, 0, TimeSpan.Zero);
    private readonly Func<Type, string, bool> skip;
    private int counter;

    /// <summary>Initializes a new instance of the <see cref="ModelFiller"/> class.</summary>
    /// <param name="skip">Properties left at their default (type, property name).</param>
    public ModelFiller(Func<Type, string, bool>? skip = null) => this.skip = skip ?? ((_, _) => false);

    /// <summary>Builds a filled instance of <paramref name="type"/>.</summary>
    public object Fill(Type type) => Value(type, "root", 0)!;

    private object? Value(Type type, string name, int depth)
    {
        var n = ++counter;
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return Value(inner, name, depth);
        }

        if (type == typeof(string))
        {
            return $"{name}-{n}";
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            return values.GetValue(values.Length - 1 - (n % Math.Min(values.Length, 2)));
        }

        if (type == typeof(int)) return 100 + n;
        if (type == typeof(uint)) return (uint)(200 + n);
        if (type == typeof(long)) return 300_000L + n;
        if (type == typeof(ulong)) return 400_000UL + (ulong)n;
        if (type == typeof(short)) return (short)(50 + n);
        if (type == typeof(ushort)) return (ushort)(60 + n);
        if (type == typeof(byte)) return (byte)(n % 200 + 1);
        if (type == typeof(sbyte)) return (sbyte)(n % 100 + 1);
        if (type == typeof(double)) return 0.5 + n;
        if (type == typeof(float)) return 0.25f + n;
        if (type == typeof(decimal)) return 0.75m + n;
        if (type == typeof(Guid)) return new Guid(n, 0x4b45, 0x4b45, 1, 2, 3, 4, 5, 6, 7, 8);
        if (type == typeof(DateTimeOffset)) return Start.AddMinutes(n);
        if (type == typeof(DateTime)) return Start.UtcDateTime.AddMinutes(n);
        if (type == typeof(TimeSpan)) return TimeSpan.FromMinutes(n);

        if (depth > 10)
        {
            return null;
        }

        if (Generic(type, typeof(Dictionary<,>)) is { } dictionaryType)
        {
            var args = dictionaryType.GetGenericArguments();
            var dictionary = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(args))!;
            for (var i = 0; i < 2; i++)
            {
                dictionary[Value(args[0], name + "Key", depth + 1)!] = Value(args[1], name, depth + 1);
            }

            return dictionary;
        }

        if (type.IsArray || Generic(type, typeof(IEnumerable<>)) is not null)
        {
            var item = type.IsArray ? type.GetElementType()! : Generic(type, typeof(IEnumerable<>))!.GetGenericArguments()[0];
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item))!;
            for (var i = 0; i < 2; i++)
            {
                list.Add(Value(item, name, depth + 1));
            }

            if (type.IsArray)
            {
                var array = Array.CreateInstance(item, list.Count);
                list.CopyTo(array, 0);
                return array;
            }

            if (type.IsAssignableFrom(list.GetType()))
            {
                return list;
            }

            return Activator.CreateInstance(type, list);
        }

        return Object(type, depth);
    }

    private object Object(Type type, int depth)
    {
        object instance;
        var parameterless = type.GetConstructor(Type.EmptyTypes);
        if (parameterless is not null)
        {
            instance = parameterless.Invoke(null);
        }
        else
        {
            var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
            instance = constructor.Invoke([.. constructor.GetParameters().Select(p => Value(p.ParameterType, p.Name!, depth + 1))]);
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.MetadataToken))
        {
            if (property.SetMethod is not { IsPublic: true } || property.GetIndexParameters().Length > 0
                || property.GetCustomAttributes().Any(a => a.GetType().Name == nameof(JsonIgnoreAttribute)) || skip(type, property.Name))
            {
                continue;
            }

            property.SetValue(instance, Value(property.PropertyType, property.Name, depth + 1));
        }

        return instance;
    }

    private static Type? Generic(Type type, Type definition)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == definition)
        {
            return type;
        }

        return type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition);
    }
}
