using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace PrintHTML.Core.Templates
{
    /// <summary>Reads values from dictionaries, lists and objects.</summary>
    internal sealed class TemplateData
    {
        private readonly Dictionary<Type, Shape> _shapes = new Dictionary<Type, Shape>();
        private readonly Action<int> _spend;

        /// <param name="spend">Told about the work of a search, so that the caller can stop it.</param>
        public TemplateData(Action<int> spend) { _spend = spend; }

        /// <summary>True for everything that can be enumerated except strings and dictionaries.</summary>
        public bool IsList(object? value) => value is IEnumerable && !(value is string) && !ShapeOf(value).IsDictionary;

        /// <summary>False for null, false, 0, an empty string and an empty list.</summary>
        public bool IsTrue(object? value)
        {
            switch (value)
            {
                case null: return false;
                case bool flag: return flag;
                case string text: return text.Length > 0;
            }
            if (IsList(value)) return Items(value).Any();
            return !TemplateValue.IsNumber(value) || Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0;
        }

        /// <summary>
        /// Turns the values of JSON libraries (JObject, JsonNode, JsonElement) into plain ones by way of their JSON text.
        /// The libraries are only known by name, because most programs do without them.
        /// </summary>
        public object? ToPlain(object? value)
        {
            MethodInfo? writer = value == null ? null : ShapeOf(value).JsonWriter;
            if (writer == null) return value;
            object?[] arguments = writer.GetParameters().Select(p => p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, 0) : null).ToArray();
            string json = (string)writer.Invoke(value, arguments)!;
            _spend(5 + json.Length / 10);
            return JsonParser.Parse(json);
        }

        /// <summary>The items of a list (without keys), or the names and values of a dictionary or an object.</summary>
        public IEnumerable<KeyValuePair<object?, object?>> Items(object? value)
            => ReadItems(value).Select(item => new KeyValuePair<object?, object?>(item.Key, ToPlain(item.Value)));

        private IEnumerable<KeyValuePair<object?, object?>> ReadItems(object? value)
        {
            if (value is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary) yield return new KeyValuePair<object?, object?>(entry.Key, entry.Value);
            }
            else if (value is IEnumerable list && !(value is string))
            {
                bool hasKeys = ShapeOf(value).IsDictionary;
                foreach (object? item in list)
                {
                    object? key = null, itemValue = item;
                    if (hasKeys)
                    {
                        TryGet(item, "Key", out key);
                        TryGet(item, "Value", out itemValue);
                    }
                    yield return new KeyValuePair<object?, object?>(key, itemValue);
                }
            }
            else if (value != null && Type.GetTypeCode(value.GetType()) == TypeCode.Object)
            {
                foreach (KeyValuePair<string, Func<object, object?>> member in ShapeOf(value).Members)
                    yield return new KeyValuePair<object?, object?>(member.Key, member.Value(value));
            }
        }

        /// <summary>
        /// Finds a key of a dictionary, an index of a list, or a public property or field of any other object.
        /// The exact name wins, otherwise upper and lower case do not matter.
        /// </summary>
        /// <param name="inScope">The name stands alone, so only values that have names of their own are searched.</param>
        public bool TryGet(object? value, string name, out object? result, bool inScope = false)
        {
            bool found = TryRead(value, name, out result, inScope);
            result = ToPlain(result);
            return found;
        }

        private bool TryRead(object? value, string name, out object? result, bool inScope)
        {
            Pay(name);
            result = null;
            if (value == null) return false;

            Shape shape = ShapeOf(value);
            if (shape.IsDictionary)
            {
                // Dictionaries with other keys may throw when they are asked for a string.
                if (!shape.HasStringKeys || !(value is IDictionary dictionary) || !dictionary.Contains(name)) return TrySearch(value, name, out result);
                result = dictionary[name];
                return true;
            }
            if (value is IEnumerable list && !(value is string) && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                result = list.Cast<object?>().ElementAtOrDefault(index);
                return true; // a cell that is missing in a row must not come from an outer list
            }
            if (value is ICollection items && !inScope && IsSize(name))
            {
                result = items.Count;
                return true;
            }
            if (inScope && !shape.HasNames) return false;
            if (!shape.Members.TryGetValue(name, out Func<object, object?>? read) && !shape.MembersIgnoringCase.TryGetValue(name, out read)) return false;
            _spend(5); // reflection is slow
            result = read(value);
            return true;
        }

        /// <summary>Compares the name with the keys of a dictionary one by one.</summary>
        private bool TrySearch(object dictionary, string name, out object? result)
        {
            result = null;
            bool found = false;
            foreach (KeyValuePair<object?, object?> entry in Items(dictionary))
            {
                Pay(name);
                string? key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture);
                if (key == name)
                {
                    result = entry.Value;
                    return true;
                }
                if (found || !name.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                result = entry.Value;
                found = true;
            }
            return found;
        }

        /// <summary>In .NET an array has a length and a list a count. A template should not have to know which one it gets.</summary>
        private static bool IsSize(string name) => name.Equals("count", StringComparison.OrdinalIgnoreCase) || name.Equals("length", StringComparison.OrdinalIgnoreCase);

        /// <summary>Looking up or comparing a name takes no time worth mentioning, unless the name is very long.</summary>
        private void Pay(string name) => _spend(1 + name.Length / 10);

        private Shape ShapeOf(object value)
        {
            Type type = value.GetType();
            if (!_shapes.TryGetValue(type, out Shape? shape)) _shapes.Add(type, shape = new Shape(type));
            return shape;
        }

        /// <summary>What has to be known about a type; collected once, because reflection is slow.</summary>
        private sealed class Shape
        {
            public Shape(Type type)
            {
                // ExpandoObject, for example, is a generic dictionary only.
                Type? dictionary = type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
                IsDictionary = dictionary != null || typeof(IDictionary).IsAssignableFrom(type);
                HasStringKeys = dictionary?.GetGenericArguments()[0] == typeof(string);
                bool isPlainList = typeof(IEnumerable).IsAssignableFrom(type)
                    && (type.IsArray || type.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true);
                HasNames = Type.GetTypeCode(type) == TypeCode.Object && !isPlainList;
                JsonWriter = FindJsonWriter(type);

                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
                foreach (PropertyInfo property in type.GetProperties(flags))
                {
                    if (property.GetGetMethod() != null && property.GetIndexParameters().Length == 0) Add(property.Name, property.GetValue);
                }
                foreach (FieldInfo field in type.GetFields(flags)) Add(field.Name, field.GetValue);
            }

            public bool IsDictionary { get; }

            public bool HasStringKeys { get; }

            /// <summary>
            /// False for strings, numbers, arrays and the collections of .NET. Their properties need a path (items.Count),
            /// because a plain {{count}} must not print the size of a list when an item has no count.
            /// </summary>
            public bool HasNames { get; }

            /// <summary>The method that returns the JSON text of a value; null for everything that does not come from a JSON library.</summary>
            public MethodInfo? JsonWriter { get; }

            public Dictionary<string, Func<object, object?>> Members { get; } = new Dictionary<string, Func<object, object?>>();

            public Dictionary<string, Func<object, object?>> MembersIgnoringCase { get; }
                = new Dictionary<string, Func<object, object?>>(StringComparer.OrdinalIgnoreCase);

            private static MethodInfo? FindJsonWriter(Type type)
            {
                switch (type.Namespace)
                {
                    case "System.Text.Json": return type.GetMethod("GetRawText"); // JsonElement
                    case "System.Text.Json.Nodes": return type.GetMethods().FirstOrDefault(m => m.Name == "ToJsonString");
                    // ToString(Formatting, JsonConverter[])
                    case "Newtonsoft.Json.Linq": return type.GetMethods().FirstOrDefault(m => m.Name == "ToString" && m.GetParameters().FirstOrDefault()?.ParameterType.IsEnum == true);
                    default: return null;
                }
            }

            private void Add(string name, Func<object, object?> read)
            {
                // Members of a derived class come before those they hide.
                if (!Members.ContainsKey(name)) Members.Add(name, read);
                if (!MembersIgnoringCase.ContainsKey(name)) MembersIgnoringCase.Add(name, read);
            }
        }
    }
}
