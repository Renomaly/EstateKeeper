using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Storage;

/// <summary>
/// Which JSON properties a build of EstateKeeper knows for each saved type, so data written by another build can be
/// merged without losing what one of them didn't understand.
/// </summary>
public sealed class SavedModel
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, Type>> Shapes = new();
    private static readonly Lazy<SavedModel> Stable349 = new(() => FromResource("stable-0.1.0.349.txt"));

    private readonly Func<Type, string, bool> knows;

    private SavedModel(Func<Type, string, bool> knows) => this.knows = knows;

    /// <summary>Gets the model of this build.</summary>
    public static SavedModel Current { get; } = new((type, name) => PropertiesOf(type).ContainsKey(name));

    /// <summary>
    /// Gets the model of stable 0.1.0.349 (Release 12): the last build that drops properties it doesn't know when it
    /// saves. Every later build keeps them.
    /// </summary>
    public static SavedModel Release12 => Stable349.Value;

    /// <summary>Gets whether this build reads and writes JSON property <paramref name="name"/> of <paramref name="type"/>.</summary>
    public bool Knows(Type type, string name)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(name);
        return knows(type, name);
    }

    /// <summary>Gets the JSON properties of <paramref name="type"/> in this build, by JSON name (camelCase), with their types.</summary>
    public static IReadOnlyDictionary<string, Type> PropertiesOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Shapes.GetOrAdd(type, static t =>
        {
            var properties = new Dictionary<string, Type>(StringComparer.Ordinal);
            if (IsLeaf(t) || ItemType(t) is not null)
            {
                return properties;
            }

            foreach (var property in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0 || property.GetMethod is null || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
                {
                    continue;
                }

                var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                properties[name] = property.PropertyType;
            }

            return properties;
        });
    }

    /// <summary>Gets the element type of a list or the value type of a dictionary, or null for anything else.</summary>
    public static Type? ItemType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        var dictionary = Interface(type, typeof(IDictionary<,>)) ?? Interface(type, typeof(IReadOnlyDictionary<,>));
        if (dictionary is not null)
        {
            return dictionary.GetGenericArguments()[1];
        }

        return Interface(type, typeof(IEnumerable<>))?.GetGenericArguments()[0];
    }

    /// <summary>Gets whether <paramref name="type"/> is a dictionary (saved as a JSON object keyed by its keys).</summary>
    public static bool IsDictionary(Type type) =>
        Interface(type, typeof(IDictionary<,>)) is not null || Interface(type, typeof(IReadOnlyDictionary<,>)) is not null;

    private static bool IsLeaf(Type type)
    {
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        return plain.IsPrimitive || plain.IsEnum || plain == typeof(string) || plain == typeof(decimal) || plain == typeof(Guid)
            || plain == typeof(DateTime) || plain == typeof(DateTimeOffset) || plain == typeof(TimeSpan) || plain == typeof(DateOnly) || plain == typeof(TimeOnly);
    }

    private static Type? Interface(Type type, Type generic)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == generic)
        {
            return type;
        }

        return type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == generic);
    }

    private static SavedModel FromResource(string name)
    {
        var assembly = typeof(SavedModel).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        var known = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var dot = line.LastIndexOf('.');
            known.Add($"{line[..dot]}|{JsonNamingPolicy.CamelCase.ConvertName(line[(dot + 1)..])}");
        }

        return new SavedModel((type, property) => known.Contains($"{type.FullName}|{property}"));
    }
}
