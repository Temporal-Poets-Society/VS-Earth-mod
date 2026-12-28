using System;
using System.Reflection;

namespace EarthMap.Core
{
    /// <summary>
    /// Hands a longitude provider to another mod by reflection only, without referencing its assembly: calls a public
    /// instance method SetLongitudeProvider(Func&lt;double, double?&gt;) on the given object, or reports that it has none.
    /// Used for AstraTerra (AGPL-3.0, optional), whose sky reads every longitude through that provider; a version
    /// without the method is simply left alone. Never throws.
    /// </summary>
    public static class LongitudeProviderBinding
    {
        public const string SystemType = "AstraTerra.AstraTerraModSystem";
        public const string ModId = "astraterra";
        public const string MethodName = "SetLongitudeProvider";
        public const string ConfigField = "config";
        public const string LongitudeAwareSunProperty = "LongitudeAwareSun";

        public enum Result
        {
            /// <summary>The provider (or null, clearing it) was handed over.</summary>
            Bound,
            /// <summary>No target, or the target has no SetLongitudeProvider(Func&lt;double, double?&gt;).</summary>
            NoMethod,
            /// <summary>The method exists but threw (for example, called before that mod started on this side).</summary>
            Failed,
        }

        /// <summary>The method on a type, or null.</summary>
        public static MethodInfo Find(Type type)
        {
            return FindMethod(type, MethodName, new[] { typeof(Func<double, double?>) });
        }

        /// <summary>Finds a public instance method with the given parameters, or null.</summary>
        internal static MethodInfo FindMethod(Type type, string name, Type[] parameters)
        {
            if (type == null) return null;
            try
            {
                return type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null, parameters, null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Calls target.SetLongitudeProvider(provider); null clears it. The error is set when Failed.</summary>
        public static Result TrySet(object target, Func<double, double?> provider, out string error)
        {
            error = null;
            var method = Find(target?.GetType());
            if (method == null) return Result.NoMethod;
            return TryInvoke(target, method, new object[] { provider }, out _, out error) ? Result.Bound : Result.Failed;
        }

        /// <summary>Formats an exception, unwrapping a reflection invocation failure.</summary>
        internal static string ErrorText(Exception e)
        {
            var x = e is TargetInvocationException ? (e.InnerException ?? e) : e;
            return x.GetType().Name + ": " + x.Message;
        }

        /// <summary>Invokes a method and reports its result or error.</summary>
        internal static bool TryInvoke(object target, MethodInfo method, object[] arguments, out object result, out string error)
        {
            try
            {
                result = method.Invoke(target, arguments);
                error = null;
                return true;
            }
            catch (Exception e)
            {
                error = ErrorText(e);
                result = null;
                return false;
            }
        }
    }
}
