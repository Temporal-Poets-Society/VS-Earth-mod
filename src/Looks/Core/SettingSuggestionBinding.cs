using System;
using System.Reflection;

namespace EarthMap.Core
{
    /// <summary>
    /// Suggests a setting to another mod by reflection only, without referencing its assembly: calls a public instance
    /// method bool SuggestSetting(string name, string value) on the given object, or reports that it has none. Used for
    /// AstraTerra (AGPL-3.0, optional), which takes a suggestion only for a drawing setting the player left at its default
    /// and never saves it. Never throws.
    /// </summary>
    public static class SettingSuggestionBinding
    {
        public const string MethodName = "SuggestSetting";

        public enum Result
        {
            /// <summary>The suggestion now holds.</summary>
            Applied,
            /// <summary>The target kept its own value (the player set it, or turned suggestions off).</summary>
            Kept,
            /// <summary>No target, or the target has no bool SuggestSetting(string, string).</summary>
            NoMethod,
            /// <summary>The method exists but threw (an unknown setting or value, or called before that mod started).</summary>
            Failed,
        }

        /// <summary>The method on a type, or null.</summary>
        public static MethodInfo Find(Type type)
        {
            var method = LongitudeProviderBinding.FindMethod(type, MethodName, new[] { typeof(string), typeof(string) });
            return method?.ReturnType == typeof(bool) ? method : null;
        }

        /// <summary>Calls target.SuggestSetting(name, value). The error is set when Failed.</summary>
        public static Result TrySuggest(object target, string name, string value, out string error)
        {
            error = null;
            var method = Find(target?.GetType());
            if (method == null) return Result.NoMethod;
            if (!LongitudeProviderBinding.TryInvoke(target, method, new object[] { name, value }, out object result, out error))
                return Result.Failed;
            return (bool)result ? Result.Applied : Result.Kept;
        }
    }
}
