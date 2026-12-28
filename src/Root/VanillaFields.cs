using System;
using HarmonyLib;

namespace EarthMap
{
    /// <summary>Looks up a non-public instance field of the game that Earth reads, checking that it is still there and of the
    /// type Earth reads it as. The vanilla tables' field binds and the ore code's own reads share it.</summary>
    static class VanillaFields
    {
        /// <summary>The field reference, or null with what is wrong (missing, static, or of another type).</summary>
        internal static AccessTools.FieldRef<TOwner, TValue> Resolved<TOwner, TValue>(string field, out string problem)
        {
            problem = null;
            try
            {
                var f = AccessTools.Field(typeof(TOwner), field);
                if (f == null) problem = "not found";
                else if (f.IsStatic) problem = "changed (static)";
                else if (f.FieldType != typeof(TValue)) problem = "changed (a " + f.FieldType.Name + ", not a " + typeof(TValue).Name + ")";
                else return AccessTools.FieldRefAccess<TOwner, TValue>(f);
            }
            catch (Exception e) { problem = "can't be read (" + e.GetType().Name + ": " + e.Message + ")"; }
            return null;
        }
    }
}
